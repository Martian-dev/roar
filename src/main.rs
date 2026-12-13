mod engine;

use anyhow::{Result, ensure};
use engine::Engine;
use std::{env, time::Instant};

fn transcribe(engine: &Engine, file: &str) -> Result<String> {
    let mut reader = hound::WavReader::open(file)?;
    let spec = reader.spec();
    ensure!(
        spec.bits_per_sample == 16
            && spec.sample_format == hound::SampleFormat::Int
            && spec.channels > 0
            && (8000..=192000).contains(&spec.sample_rate),
        "Expected 16-bit PCM WAV at 8–192 kHz"
    );
    let session = engine.begin(spec.sample_rate);
    let mut samples = reader.samples::<i16>();
    let start = Instant::now();
    let mut count = 0;
    let mut first = None;
    loop {
        let mut chunk = Vec::with_capacity(spec.sample_rate as usize / 50);
        for _ in 0..spec.sample_rate / 50 {
            let Some(s) = samples.next() else { break };
            let mut sum = s? as f32;
            for _ in 1..spec.channels {
                sum += samples
                    .next()
                    .ok_or_else(|| anyhow::anyhow!("Incomplete sample"))??
                    as f32;
            }
            chunk.push(sum / (32768.0 * spec.channels as f32));
        }
        if chunk.is_empty() {
            break;
        }
        count += chunk.len();
        if session.push(&chunk) && first.is_none() && !session.text()?.is_empty() {
            first = Some(count * 1000 / spec.sample_rate as usize);
        }
    }
    let stop = Instant::now();
    let text = session.finish()?;
    eprintln!(
        "{} ms audio | first partial at {:?} ms of audio | {} ms decode | {} ms flush",
        count * 1000 / spec.sample_rate as usize,
        first,
        stop.duration_since(start).as_millis(),
        stop.elapsed().as_millis()
    );
    Ok(text)
}

mod capture;
use anyhow::{Context, bail};
use capture::{Audio, Capture};
use cpal::traits::DeviceTrait;
use std::{
    io::{self, BufRead, Write},
    sync::mpsc::{self, RecvTimeoutError},
    thread,
    time::Duration,
};

fn decode(rx: mpsc::Receiver<Audio>, desktop: bool) -> Result<()> {
    let engine = Engine::load()?;
    if desktop {
        println!("ready");
    }
    let mut active = None;
    let mut last = String::new();
    for event in rx {
        match event {
            Audio::Begin(rate) => {
                last.clear();
                active = Some(engine.begin(rate));
            }
            Audio::Samples(chunk) => {
                let session = active.as_ref().context("Missing speech session")?;
                if session.push(&chunk) && desktop {
                    let text = session.text()?;
                    if text != last {
                        println!("partial {text}");
                        last = text;
                    }
                }
            }
            Audio::Cancel => {
                active = None;
                if desktop {
                    println!("cancelled");
                }
            }
            Audio::End(path) => {
                let result = active.take().context("Missing speech session")?.finish()?;
                if desktop {
                    // The tray removes the journal only after saving the result.
                    println!(
                        "final {} {result}",
                        path.file_name().unwrap().to_string_lossy()
                    );
                } else {
                    ensure!(
                        !result.is_empty(),
                        "No words detected. Recording retained at {}",
                        path.display()
                    );
                    writeln!(io::stdout().lock(), "{result}")?;
                    std::fs::remove_file(path)?;
                }
            }
        }
    }
    Ok(())
}

fn listen(desktop: bool) -> Result<()> {
    let (tx, rx) = mpsc::channel();
    let mut capture = None;
    let (commands, input) = mpsc::channel();
    let decoder = thread::spawn(move || decode(rx, desktop));
    if !desktop {
        commands.send("start".to_string())?;
    }
    thread::spawn(move || {
        for line in io::stdin().lock().lines().map_while(Result::ok) {
            if commands
                .send(if desktop { line } else { "stop".into() })
                .is_err()
                || !desktop
            {
                break;
            }
        }
    });
    loop {
        if decoder.is_finished() {
            break;
        }
        if capture.as_ref().is_some_and(Capture::failed) {
            capture.take().unwrap().stop(&tx, false)?;
            bail!("Microphone stopped responding");
        }
        let cmd = match input.recv_timeout(Duration::from_millis(100)) {
            Ok(cmd) => cmd,
            Err(RecvTimeoutError::Timeout) => continue,
            Err(RecvTimeoutError::Disconnected) => break,
        };
        match cmd.as_str() {
            "start" if capture.is_none() => match Capture::start(tx.clone(), desktop) {
                Ok(mic) => {
                    capture = Some(mic);
                    if desktop {
                        println!("listening");
                    } else {
                        eprintln!("Listening. Press Enter to finish.");
                    }
                }
                Err(e) if desktop => println!("error {e:#}"),
                Err(e) => return Err(e),
            },
            "stop" | "cancel" => {
                if let Some(mic) = capture.take() {
                    mic.stop(&tx, cmd == "cancel")?;
                }
                if !desktop {
                    break;
                }
            }
            "quit" => break,
            _ => {}
        }
    }
    if let Some(mic) = capture {
        mic.stop(&tx, false)?;
    }
    drop(tx);
    decoder
        .join()
        .map_err(|_| anyhow::anyhow!("Speech worker stopped"))?
}

fn main() -> Result<()> {
    let mut args = env::args().skip(1);
    match args.next().as_deref() {
        Some("worker") => listen(true),
        Some("listen") => listen(false),
        Some("device") => {
            let device = capture::device()?;
            println!("{} • {:?}", device.name()?, device.default_input_config()?);
            Ok(())
        }
        Some("transcribe") if args.len() > 0 => {
            let start = Instant::now();
            let engine = Engine::load()?;
            eprintln!("Loaded in {} ms", start.elapsed().as_millis());
            for file in args {
                println!("{}", transcribe(&engine, &file)?);
            }
            Ok(())
        }
        None | Some("--help" | "-h") => {
            println!(
                "roar listen               Record until Enter\nroar device               Show default microphone\nroar transcribe FILE...   Decode 16-bit PCM WAV files"
            );
            Ok(())
        }
        _ => bail!("Use roar --help for usage"),
    }
}
