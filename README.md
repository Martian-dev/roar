# Roar

English dictation for Windows, including agents running inside Windows Terminal and WSL. The Rust engine also runs as a command-line tool. Speech recognition runs locally on the CPU.

## Everyday use

1. Open **Roar** from Windows Start. Leave it in the tray to keep the model warm.
2. Put the cursor in your agent's input. Press **Ctrl + Alt + Space** once. Speak when the overlay says **Listening**.
3. Pause as long as you need. Press the shortcut again to finish. **Esc** discards the recording when the overlay offers that shortcut.
4. Review the inserted text and submit it yourself.

Right-click the tray waveform to choose a profile, turn off automatic pasting, copy recent thoughts, find recovery audio or quit. Roar remembers the profile and paste preference.

| Profile | Output |
| --- | --- |
| Verbatim | The model's words and punctuation, flattened to one line |
| Clean (default) | Also removes standalone “um” and “uh”, capitalizes the first character and adds a final period where appropriate |
| Developer | Also applies a small vocabulary for names like TypeScript, WSL2 and GitHub |

Try switching profiles and selecting a previous thought to copy it with different formatting. These are deterministic rules. They can misinterpret words. No LLM rewrites your prompt.

Roar replaces the Windows clipboard and sends a paste shortcut. It never presses Enter. If it detects a focus change or held modifiers, it leaves the text on the clipboard for manual pasting. Windows focus handles cannot distinguish every browser tab, terminal pane or field. Disable automatic pasting when moving between targets. Elevated apps and custom terminal keybindings may require manual paste.

## Data and recovery

- Windows stores the last 20 raw transcripts in plain text under `%LOCALAPPDATA%\Roar\history`. **Recent thoughts → Clear history** removes them. Windows clipboard history and sync settings are separate.
- A WAV is checkpointed roughly every quarter second in `%LOCALAPPDATA%\Roar\recovery`. Success and explicit cancellation remove the WAV. A crash, empty transcript or interrupted session can leave audio there. Checkpoints are best effort. Delete retained audio manually when done.
- The microphone opens on demand. Loading the model happens separately, so audio can queue during startup. If the speech process crashes, recording stops. Use the shortcut again to restart it.
- Roar makes no network calls during dictation. Setup downloads dependencies and weights. The MIT license covers this code. The [NVIDIA model](https://huggingface.co/nvidia/nemotron-speech-streaming-en-0.6b) and third-party runtimes have their own licenses.

To retry a saved WAV from PowerShell, replace the example filename.

```powershell
cd "$env:LOCALAPPDATA\Roar"
.\roar.exe transcribe .\recovery\example.wav
```

## Build from source

Windows x64 needs a current stable Rust MSVC toolchain, Visual Studio C++ Build Tools and the .NET Framework compiler. Quit the tray before rebuilding. From PowerShell in the repository root run

```powershell
.\windows\install.ps1
```

This builds the CLI and native Windows Forms tray, verifies the model archive's SHA-256, checks startup, and creates a per-user Start menu entry. It does not enable launch at login. If the shortcut is taken, the check reports a conflict.

Linux and macOS have a CLI only. Install Rust and the system build tools. On Ubuntu also install `pkg-config libasound2-dev curl bzip2`. Run from the repository root.

```sh
./scripts/model.sh
cargo build --locked --release
./target/release/roar device
./target/release/roar listen > thought.txt
./target/release/roar transcribe models/en/test_wavs/0.wav
```

Press Enter to finish CLI recording. Diagnostics go to stderr. WAV input must be signed 16-bit PCM at 8–192 kHz. The CLI uses `./recovery` for temporary audio. WSL users can use the Windows tray directly even when Linux has no microphone device.

## Engine and tests

The Rust worker uses CPAL, a separate WAV writer, and [sherpa-onnx](https://k2-fsa.github.io/sherpa/onnx/nemo/nemotron-streaming.html) with the 160 ms INT8 Nemotron streaming English model. Silence detection never ends a session. A short tail of zeroes flushes the model's delayed tokens on explicit stop. The tray talks to a long-lived worker over standard input and output.

- `ROAR_THREADS` controls inference threads, default 5.
- `ROAR_MODEL` selects a compatible streaming transducer directory. Defaults to `models/en` beside the executable or in the working directory.
- `ROAR_RECOVERY` overrides the CLI recovery folder.

```sh
cargo test --release
# Include the real model test with 12 seconds of silence between two phrases.
cargo test --release -- --include-ignored
cargo clippy --release --all-targets -- -D warnings
```

On Windows, quit the tray and run `./tests/tray.ps1` to exercise the hotkey message handler, overlay, profiles, cancellation and restart with a stub worker. The installer's `RoarTray.exe --check` verifies shortcut registration and real model readiness. Neither opens the microphone.

Current scope is English, CPU inference, toggle recording and local processing. There is no cloud provider, mobile app, macOS tray or global Linux shortcut yet.
