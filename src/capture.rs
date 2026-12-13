//! The audio callback never waits on disk or inference. The journal thread
//! checkpoints a readable WAV even while the decoder is still loading.
use anyhow::{Context, Result, bail, ensure};
use cpal::{
    FromSample, Sample, SizedSample, Stream, StreamConfig,
    traits::{DeviceTrait, HostTrait, StreamTrait},
};
use std::{
    fs,
    path::PathBuf,
    sync::mpsc::{self, Sender},
    thread,
    time::{SystemTime, UNIX_EPOCH},
};

pub enum Audio {
    Begin(u32),
    Samples(Vec<f32>),
    End(PathBuf),
    Cancel,
}

pub struct Capture {
    stream: Stream,
    journal: Journal,
}

struct Journal {
    path: PathBuf,
    writer: thread::JoinHandle<Result<()>>,
}

type Packet = Result<Vec<f32>>;

fn mono<T: Sample>(data: &[T], channels: usize) -> Vec<f32>
where
    f32: FromSample<T>,
{
    data.chunks_exact(channels)
        .map(|frame| frame.iter().map(|&s| s.to_sample::<f32>()).sum::<f32>() / channels as f32)
        .collect()
}

fn input<T: SizedSample>(
    device: &cpal::Device,
    config: &StreamConfig,
    tx: Sender<Packet>,
) -> Result<Stream>
where
    f32: FromSample<T>,
{
    let channels = config.channels as usize;
    let errors = tx.clone();
    Ok(device.build_input_stream(
        config,
        move |data: &[T], _| {
            let _ = tx.send(Ok(mono(data, channels)));
        },
        move |error| {
            let _ = errors.send(Err(error.into()));
        },
        None,
    )?)
}

pub fn device() -> Result<cpal::Device> {
    cpal::default_host()
        .default_input_device()
        .context("No default microphone. Check your sound settings.")
}

impl Capture {
    pub fn start(decoder: Sender<Audio>, live: bool) -> Result<Self> {
        let device = device()?;
        let format = device.default_input_config()?;
        let config = format.config();
        let rate = config.sample_rate.0;
        ensure!(
            (8000..=192000).contains(&rate) && config.channels > 0,
            "Unsupported microphone format"
        );
        let (tx, rx) = mpsc::channel();
        use cpal::SampleFormat::*;
        let stream = match format.sample_format() {
            F32 => input::<f32>(&device, &config, tx),
            I16 => input::<i16>(&device, &config, tx),
            I32 => input::<i32>(&device, &config, tx),
            U16 => input::<u16>(&device, &config, tx),
            other => bail!("Unsupported microphone format {other}"),
        }
        .context("Cannot open microphone. Check microphone permissions.")?;
        let journal = Journal::start(rate, rx, decoder, live)?;
        if let Err(err) = stream.play() {
            drop(stream);
            let _ = journal.writer.join();
            let _ = fs::remove_file(journal.path);
            return Err(err.into());
        }
        Ok(Self { stream, journal })
    }

    pub fn failed(&self) -> bool {
        self.journal.writer.is_finished()
    }

    pub fn stop(self, decoder: &Sender<Audio>, cancel: bool) -> Result<()> {
        drop(self.stream);
        self.journal.close(decoder, cancel)
    }
}

impl Journal {
    fn start(
        rate: u32,
        rx: mpsc::Receiver<Packet>,
        decoder: Sender<Audio>,
        live: bool,
    ) -> Result<Self> {
        let folder = std::env::var_os("ROAR_RECOVERY")
            .map(PathBuf::from)
            .unwrap_or_else(|| PathBuf::from("recovery"));
        fs::create_dir_all(&folder)?;
        let path = folder.join(format!(
            "{}-{}.wav",
            SystemTime::now().duration_since(UNIX_EPOCH)?.as_millis(),
            std::process::id()
        ));
        Self::open(path, rate, rx, decoder, live)
    }

    fn open(
        path: PathBuf,
        rate: u32,
        rx: mpsc::Receiver<Packet>,
        decoder: Sender<Audio>,
        live: bool,
    ) -> Result<Self> {
        let mut wav = hound::WavWriter::new(
            std::io::BufWriter::new(fs::File::create_new(&path)?),
            hound::WavSpec {
                channels: 1,
                sample_rate: rate,
                bits_per_sample: 16,
                sample_format: hound::SampleFormat::Int,
            },
        )?;

        decoder.send(Audio::Begin(rate))?;
        let writer = thread::spawn(move || {
            let mut since_flush = 0;
            let mut peak = 0f32;
            let mut meter = 0;
            for packet in rx {
                let data = packet?;
                for &v in &data {
                    peak = peak.max(v.abs());
                    wav.write_sample((v * 32768.0) as i16)?;
                }
                since_flush += data.len();
                meter += data.len();
                if live && meter >= rate as usize / 15 {
                    println!("level {}", (peak * 100.0).min(100.0) as u32);
                    meter = 0;
                    peak = 0.0;
                }
                if since_flush >= rate as usize / 4 {
                    wav.flush()?;
                    since_flush = 0;
                }
                decoder.send(Audio::Samples(data))?;
            }
            wav.finalize()?;
            Ok(())
        });
        Ok(Self { path, writer })
    }

    fn close(self, decoder: &Sender<Audio>, cancel: bool) -> Result<()> {
        self.writer
            .join()
            .map_err(|_| anyhow::anyhow!("Audio writer stopped"))??;
        if cancel {
            fs::remove_file(self.path)?;
            decoder.send(Audio::Cancel)?;
        } else {
            decoder.send(Audio::End(self.path))?;
        }
        Ok(())
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn journal_preserves_interrupted_audio_but_discards_cancelled_audio() -> Result<()> {
        for action in ["crash", "cancel", "finish"] {
            let path =
                std::env::temp_dir().join(format!("roar-test-{}-{action}.wav", std::process::id()));
            let (tx, rx) = mpsc::channel();
            let (decode, events) = mpsc::channel();
            let writer = Journal::open(path.clone(), 16000, rx, decode.clone(), false)?;
            assert!(matches!(events.recv()?, Audio::Begin(16000)));
            tx.send(Ok(vec![0.5; 4000]))?;
            assert!(matches!(events.recv()?, Audio::Samples(_)));
            // A checkpoint is readable during recording, before the writer closes.
            assert_eq!(hound::WavReader::open(&path)?.duration(), 4000);
            if action == "crash" {
                tx.send(Err(anyhow::anyhow!("device disconnected")))?;
            }
            drop(tx);
            let result = writer.close(&decode, action == "cancel");
            match action {
                "cancel" => {
                    result?;
                    assert!(matches!(events.recv()?, Audio::Cancel));
                    assert!(!path.exists());
                    continue;
                }
                "finish" => {
                    result?;
                    assert!(matches!(events.recv()?, Audio::End(p) if p==path));
                }
                _ => assert!(result.is_err()),
            }
            assert_eq!(
                hound::WavReader::open(&path)?
                    .samples::<i16>()
                    .next()
                    .unwrap()?,
                16384
            );
            fs::remove_file(path)?;
        }
        Ok(())
    }

    #[test]
    fn stereo_to_mono() {
        assert_eq!(mono(&[0.0, 1.0, -0.75, 0.25], 2), vec![0.5, -0.25]);
        assert_eq!(mono(&[i16::MIN, 0i16], 1), vec![-1.0, 0.0]);
    }
}
