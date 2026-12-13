use anyhow::{Context, Result, ensure};
use sherpa_onnx::{OnlineRecognizer, OnlineRecognizerConfig, OnlineStream};
use std::{env, path::PathBuf};

pub struct Engine(OnlineRecognizer);

impl Engine {
    pub fn load() -> Result<Self> {
        let path = env::var_os("ROAR_MODEL")
            .map(PathBuf::from)
            .unwrap_or_else(|| {
                let beside_exe = env::current_exe()
                    .ok()
                    .and_then(|exe| exe.parent().map(|p| p.join("models/en")));
                beside_exe
                    .filter(|p| p.is_dir())
                    .unwrap_or_else(|| PathBuf::from("models/en"))
            });
        let file = |name: &str| -> Result<Option<String>> {
            let p = path.join(name);
            ensure!(
                p.is_file(),
                "Missing {}. Run the model setup first.",
                p.display()
            );
            Ok(Some(p.to_string_lossy().into_owned()))
        };
        let mut cfg = OnlineRecognizerConfig::default();
        let model = &mut cfg.model_config;
        model.transducer.encoder = file("encoder.int8.onnx")?;
        model.transducer.decoder = file("decoder.int8.onnx")?;
        model.transducer.joiner = file("joiner.int8.onnx")?;
        model.tokens = file("tokens.txt")?;
        model.num_threads = env::var("ROAR_THREADS")
            .ok()
            .map(|s| s.parse())
            .transpose()?
            .unwrap_or(5);
        ensure!(
            (1..=64).contains(&model.num_threads),
            "ROAR_THREADS must be between 1 and 64"
        );
        cfg.decoding_method = Some("greedy_search".into());
        // The speaker owns the end of a session. Silence is just another input.
        cfg.enable_endpoint = false;
        Ok(Self(
            OnlineRecognizer::create(&cfg).context("Could not load speech model")?,
        ))
    }

    pub fn begin(&self, rate: u32) -> Session<'_> {
        Session {
            engine: &self.0,
            stream: self.0.create_stream(),
            rate: rate as i32,
        }
    }
}

pub struct Session<'a> {
    engine: &'a OnlineRecognizer,
    stream: OnlineStream,
    rate: i32,
}

impl Session<'_> {
    pub fn push(&self, audio: &[f32]) -> bool {
        self.stream.accept_waveform(self.rate, audio);
        self.drain()
    }

    fn drain(&self) -> bool {
        let mut changed = false;
        while self.engine.is_ready(&self.stream) {
            self.engine.decode(&self.stream);
            changed = true;
        }
        changed
    }

    pub fn text(&self) -> Result<String> {
        let result = self
            .engine
            .get_result(&self.stream)
            .context("Invalid recognition result")?;
        Ok(result.text.split_whitespace().collect::<Vec<_>>().join(" "))
    }

    pub fn finish(self) -> Result<String> {
        // Flush delayed tokens even if the shortcut was pressed on the last syllable.
        self.push(&vec![0.0; self.rate as usize * 8 / 10]);
        self.stream.input_finished();
        self.drain();
        self.text()
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    #[ignore = "requires the model and samples from scripts/model.sh"]
    fn same_session_survives_twelve_second_pause() -> Result<()> {
        let engine = Engine::load()?;
        let mut wav = hound::WavReader::open("models/en/test_wavs/0.wav")?;
        let rate = wav.spec().sample_rate;
        let samples = wav
            .samples::<i16>()
            .map(|n| n.map(|n| n as f32 / 32768.0))
            .collect::<hound::Result<Vec<_>>>()?;
        let session = engine.begin(rate);
        let mut partial = false;
        for part in samples.chunks(320) {
            if session.push(part) && !session.text()?.is_empty() {
                partial = true;
            }
        }
        assert!(partial, "expected a live partial before stop");
        session.push(&vec![0.0; rate as usize * 12]);
        for part in samples.chunks(320) {
            session.push(part);
        }
        let text = session.finish()?.to_lowercase();
        assert_eq!(text.matches("early nightfall").count(), 2, "{text}");
        assert_eq!(text.matches("yellow lamps").count(), 2, "{text}");
        Ok(())
    }
}
