<p align="center"><img src="docs/header.svg" alt="Wafl: local push-to-talk dictation for Windows" width="100%"></p>

# Wafl

Local, offline push-to-talk dictation for Windows. Hold a key or mouse button, speak, and your
words are transcribed on-device and pasted into whatever app has focus. It runs
windowless in the system tray and starts with Windows.

No audio ever leaves your machine — transcription is done locally with NVIDIA Parakeet, on the CPU
or an NVIDIA GPU.

## Tech stack

- **WPF** on `net10.0-windows` (`WinExe`, runs windowless in the tray)
- **[sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) 2.0.4** running NVIDIA Parakeet, the
  speech-to-text engine — on the CPU, or through its CUDA build on an NVIDIA GPU
- **[NAudio](https://github.com/naudio/NAudio) 2.2.1** for microphone capture
- **[Hardcodet.NotifyIcon.Wpf](https://github.com/hardcodet/wpf-notifyicon) 2.0.1**
  for the system-tray icon
- **[Serilog](https://serilog.net/) 4.3.1** for logging
- **xUnit v3** on the **[Microsoft Testing Platform](https://learn.microsoft.com/dotnet/core/testing/microsoft-testing-platform-intro)** for tests

## Install

Wafl is installed from source with a single script.

**Prerequisites**

- Windows
- The [.NET SDK](https://dotnet.microsoft.com/download) (targets `net10.0`)
- A GPU is **not** needed — Parakeet runs on the CPU on any machine. On a machine with an
  NVIDIA GPU, see [GPU acceleration](#gpu-acceleration) below.

**Steps**

```powershell
git clone <repo-url> Wafl
cd Wafl
pwsh install.ps1
```

`install.ps1` publishes a self-contained, single-file `win-x64` executable to
`%LOCALAPPDATA%\Programs\Wafl\` (override with `-InstallDir`), creates a Start menu
shortcut, and starts it in the tray. The app registers itself to start at sign-in (the
**Start with Windows** setting).
Re-running republishes cleanly over an existing install. The installer stops with an
error if the publish is missing any speech-engine DLLs. `uninstall.ps1` reverses
it — stops the app, removes the install folder, the shortcut and the start-up entry, and (with
confirmation) deletes the app data.

Wafl used to be called **Bishop Flow**. Installing over an old copy removes its install folder,
shortcuts and start-up entry, and the first start of Wafl moves its settings, glossary, models,
GPU runtime and clips from `%APPDATA%\Bishop\Flow` and `%LOCALAPPDATA%\Bishop\Flow` to the Wafl
folders, so nothing is downloaded again.

On startup the app logs what the model loaded on — `Parakeet inference backend: CPU (8 threads)` or
`... NVIDIA GPU (CUDA)`.

### GPU acceleration

On a PC with an NVIDIA graphics card, **Settings → Speech model** offers **Download GPU support**:
a one-off 2.2 GB download of NVIDIA's CUDA 13 runtime, cuBLAS and cuDNN 9, and sherpa-onnx's CUDA
build, each fetched from its publisher and checked against a pinned size and SHA-256. It downloads
in the background, showing its speed and time left, and **Installing** while it unpacks each part
(closing Settings doesn't stop it), then **Restart now** (or **Save & restart**,
which also keeps any other changes in the window) switches to the GPU model, which downloads its own
2.5 GB on first start. The runtime is kept in
`%LOCALAPPDATA%\Wafl\gpu-runtime\`, so reinstalling the app doesn't lose it. If it fails
to load, the app logs why and runs on the CPU. See the GPU notes in [`CONTEXT.md`](./CONTEXT.md).

> Building by hand instead of using the script: `dotnet publish src/Wafl`
> with a self-contained `win-x64` profile. The script is the supported path.

## How it works

1. **Hold** the push-to-talk key (Right Windows key by default) or a mouse button
   (Mouse Button 4/5 or middle). A low-level keyboard or mouse hook detects the press.
2. **Capture** — NAudio records the clip while the key is held, from the system
   default microphone or a specific input device chosen in Settings.
3. **Transcribe** — NVIDIA Parakeet converts the audio to text through sherpa-onnx, on the CPU or
   an NVIDIA GPU. The model is warmed up at startup so the first dictation isn't slow.
4. **Glossary** — a list of terms biases transcription toward the correct spellings
   (e.g. .NET, MediatR, EF Core): Parakeet boosts them as hotwords while decoding.
5. **Inject** — the transcribed text is placed on the clipboard and a synthesized
   Ctrl+V pastes it into the focused app; the previous clipboard contents are
   restored a moment later. The transcript is flagged so Windows clipboard history
   (Win+V), cloud clipboard sync and clipboard managers don't keep it. Terminals
   (Windows Terminal, the classic console) don't paste on Ctrl+V, so there the text
   is typed as keystrokes instead.

Dictating again into the same window within a minute, without typing or clicking in
between, continues the previous dictation: a space is added so the sentences don't
run together. Pressing a key (Enter included) or clicking breaks the continuation. Only
the hook for your trigger is installed, so with a keyboard trigger a click isn't seen,
and with a mouse-button trigger a keystroke isn't.

If a paste lands in the wrong window, **Win+Alt+V** pastes the last transcript
again wherever the focus now is (configurable in Settings), and the tray's **Copy
last transcription** puts it on the clipboard.

Clips shorter than the minimum duration are ignored, so a stray tap of the key
does nothing. A recording stops by itself at 5 minutes (a stuck key or button can't
record forever); what was captured is still transcribed, and a balloon says so. Leading and trailing silence is trimmed from each clip, then it is
padded with 200 ms of clean silence either side and quiet speech is normalised,
before it reaches the model.

## Settings

Open **Settings** from the tray icon's menu to configure the app. The window is
grouped into Dictation, Speech model, Glossary and a collapsed Advanced section.
The microphone, the glossary, the sounds and clip saving apply live; for anything else the Save button
reads **Save & restart** and relaunches the app. The Status line shows what the
running model loaded on. Settings are persisted to
`%APPDATA%\Wafl\settings\settings.json`.

| Setting | Default | What it does |
|---|---|---|
| `PushToTalkKey` | `0x5C` (Right Windows key) | Virtual-key code of the hold-to-talk key |
| `PushToTalkMouseButton` | _null_ (use the key) | `x1` (Mouse Button 4), `x2` (Mouse Button 5) or `middle` to hold a mouse button instead of the key |
| `MinimumClipDurationMs` | `300` | Clips shorter than this (ms) are ignored |
| `PasteLastTranscriptHotkey` | `Win+Alt+V` | Global shortcut that pastes the last transcript again into the focused app, e.g. after a paste landed in the wrong window. Needs at least one of Ctrl, Alt, Shift or Win; empty turns it off. If another app already owns the combination, a tray balloon says so |
| `Model` | _empty_ (the GPU model if GPU support is downloaded, else the CPU model) | Speech model — see the [Models](#models) table below |
| `CpuInferenceThreads` | `0` (auto) | Threads CPU inference uses. `0` auto-detects the performance-core count on hybrid CPUs (falling back to the logical-processor count); a positive value overrides it. With the GPU model it only covers the little work the GPU doesn't do. |
| `ShowRecordingIndicator` | `true` | Shows a pulsing dot beside the pointer while recording and transcribing |
| `PlaySounds` | `true` | Plays Windows' own *Speech On* / *Speech Off* sounds (from `%WINDIR%\Media`) when recording starts and stops. The start sound plays alongside recording rather than delaying it; on speakers the mic may catch it. Applies live |
| `DiscordModeEnabled` | `false` | The tray's Discord Mode toggle (see [Discord Mode](#discord-mode)) |
| `GlossaryEnabled` | `true` | The tray's **Use Glossary** toggle (see [Glossary](#glossary)) |
| `StartWithWindows` | `true` | **Start Wafl when I sign in to Windows**, through an entry in the current user's Run key. Applies on save |
| `CheckForUpdates` | `true` | **Check for updates automatically**, shown only in a copy installed by the installer: checks GitHub shortly after starting and once a day, and downloads a new version ready for the next restart. The only network call besides model downloads. Applies live |
| `SaveClips` | `false` | Under Advanced: **Save my dictation clips for benchmarking**. Keeps each dictation's audio and transcript in the clips folder (see below), to test speech models against real dictation. It keeps everything you dictate, on this PC only; the oldest unreviewed clips are removed past 500 MB. **Delete saved clips** beside it removes them all. Applies live |
| `AudioDevice` | _empty_ (system default) | Input device to capture from. Empty follows the Windows default; otherwise the chosen device's name. Persisted by name, so it survives reconnects — if the saved device is absent it falls back to the default mic, and reselects automatically once reconnected. Applies on the next push-to-talk, no restart needed. |

### Models

Both models are NVIDIA's Parakeet Unified 0.6B (English), exported two ways. Pick one in Settings;
it downloads on first use.

| Model | Runs on | Download | Short clip | 60 s of speech |
|---|---|---|---|---|
| `parakeet-unified-gpu` | NVIDIA GPU (offered once [GPU support](#gpu-acceleration) is downloaded) | 2.5 GB | ~0.14 s | ~0.6 s |
| `parakeet-unified` | CPU, any machine | 660 MB | ~0.4 s | ~3.8 s |

Times are without the glossary, on an RTX 4080 and 8 CPU threads; accuracy is the same. The GPU
model holds about 4 GB of video memory while the app runs.

In a Dec 2026 benchmark (`spikes/AsrBench/FINDINGS.md` on the `spike/asr-models` branch) Parakeet
was faster than every Whisper model, on the CPU and on the GPU, and matched or beat them for
accuracy, so Whisper was removed. A saved setting naming a Whisper model, or the GPU model on a machine without the GPU
runtime, loads the default instead (logged at startup). Old Whisper models (`ggml-*.bin`) are left
in `%LOCALAPPDATA%\Wafl\models` and can be deleted by hand.

### Glossary

The glossary biases the transcriber toward domain terms it would otherwise
mis-spell. It ships with a set of common .NET terms and is editable from the
Settings window. It is stored at `%APPDATA%\Wafl\glossary\glossary.json`.

**Use Glossary** in the tray menu switches it on and off without a restart: the
model reloads in the background (a few seconds), and dictation keeps working meanwhile. Glossary
edits saved in Settings also apply without a restart.

The glossary has a speed cost that grows with the length of what you say, and it's far larger on
the GPU: a 60-second dictation takes ~11 s instead of ~4 s on the CPU, and ~12 s instead of
~0.6 s on the GPU. A sentence at a time it's bearable (about 1.5 s for an 8-second sentence on
either); for long dictation, turn it off.

- **Parakeet** boosts each term as a sherpa-onnx *hotword* during beam-search decoding, at a fixed
  strength (`ParakeetHotwords.Score`). In testing, stronger boosts started forcing glossary terms
  into ordinary speech, so it isn't configurable. Boosting can make the decoder repeat a term it
  already hears easily ("Claude Claude Claude"), so a glossary term repeated back to back is
  collapsed to one. sherpa-onnx only applies hotwords in beam search, which is where the cost
  comes from: it makes many small decoder calls, and on the GPU each call's overhead outweighs
  its work. So the GPU keeps 2 candidate transcripts at each step rather than the CPU's 4, which
  halves its cost with no accuracy lost in testing. With the glossary off or empty, Parakeet keeps
  the fast greedy decoder. Terms the
  model's tokenizer can't spell (e.g. `C#`, accented or non-Latin text) are skipped.

### Discord Mode

Discord is a lowercase, punctuation-light place — typing perfectly cased,
fully-punctuated sentences there reads stiff. **Discord Mode** rewrites each
dictation to that casual style: everything is lowercased and a single full stop
at the very end is dropped. Punctuation inside the message is kept, so
multi-sentence dictation stays readable and numbers like `3.5` survive, and `?`/`!`
are left alone since they carry tone.

Toggle it from the tray icon's menu. It's **window-aware** — the transform only
fires while a Discord client (stable, Canary, or PTB) is the foreground window,
so it's a no-op in every other app. Because leaving it on is harmless elsewhere,
the toggle is **persisted** and survives a restart (`DiscordModeEnabled` in
`settings.json`).

It does not apply to Discord open in a browser (the detection keys off the
desktop client's process name).

### Tray menu

Everything is driven from the tray icon's right-click menu, top to bottom:

- **Status** — the app name and version (e.g. `Wafl 0.1.1`; an `install.ps1` build past a release
  reads like `0.1.1-2-g3ad0900`, from `git describe`), and what the model is doing: loading,
  downloading (with progress), ready on the CPU or the NVIDIA GPU, or failed.
- **Copy last transcription** — put the most recent transcript back on the
  clipboard. Greyed out until the first dictation of the session produces text.
  (Win+Alt+V pastes it directly instead.)
- **Use Glossary** — switch the glossary on or off, live (see [Glossary](#glossary)).
- **Discord Mode** — toggle the casual-style rewrite (see above).
- **Settings…** — open the settings window.
- **Check for updates** — only in a copy installed by the installer (see
  [Releases and updates](#releases-and-updates)). Once an update has downloaded it reads
  **Restart to update to …**.
- **Troubleshooting** ▸ **Verbose logging** — toggle debug-level logging at runtime, without a
  restart. Debug logs include transcript text; normal logs never do.
- **Troubleshooting** ▸ **Open logs folder** — open the logs folder in Explorer.
- **Quit** — exit the app.

The icon itself shows the state. Idle is the app's mark — a "w" with its last arm lifted off in green, drawn
dark on a light taskbar and light on a dark one. Recording, transcribing and downloading a model
(with progress in its tooltip) are animated.

### On-disk locations

| What | Path |
|---|---|
| Settings | `%APPDATA%\Wafl\settings\settings.json` |
| Glossary | `%APPDATA%\Wafl\glossary\glossary.json` |
| Speech models (cache) | `%LOCALAPPDATA%\Wafl\models\` |
| Logs (daily, 14 days kept) | `%LOCALAPPDATA%\Wafl\logs\` |
| GPU runtime (only once downloaded) | `%LOCALAPPDATA%\Wafl\gpu-runtime\` |
| Saved dictation clips (only with `SaveClips` on) | `%LOCALAPPDATA%\Wafl\clips\` — `<timestamp>.wav` plus `<timestamp>.json` (model, backend, timings, transcript, and a `reference` for the corrected text once reviewed) |

## Development

The solution is `Wafl.slnx` with three projects:

- `src/Wafl/` — the app, organised by domain (`Audio`, `Input`, `Pipeline`,
  `Transcription`, `Injection`, `Settings`, `Tray`, `Overlay`, `Startup`,
  `Infrastructure`)
- `tests/Wafl.Tests/` — xUnit tests, mirroring those folders
- `tools/Wafl.Bench/` — the speech benchmark (see below)

```powershell
dotnet tool restore
dotnet build
dotnet test
dotnet tool run slopwatch -- analyze
```

See [`CONTEXT.md`](./CONTEXT.md) for the architecture, workflow and conventions.

### Benchmarking on your own dictation

With **Save my dictation clips for benchmarking** on, every dictation is kept as a test clip.
`bench.ps1` measures speech models on them, using the app's own transcription code:

```powershell
pwsh bench.ps1 clips              # how many clips are saved and reviewed
pwsh bench.ps1 review             # play each new clip; Enter if its text is right, or type the correction
pwsh bench.ps1 run --label before # transcribe every clip with the model the app would pick
pwsh bench.ps1 run --model parakeet-unified --glossary --label cpu-glossary
pwsh bench.ps1 run --glossary --beam 4 --label wide-beam   # glossary beam width (the app: 2 on the GPU, 4 on the CPU)
pwsh bench.ps1 results            # every run so far, side by side
```

A run reports speed (median, 95th percentile and slowest transcription, and the real-time factor)
over all clips, and the word error rate over the reviewed ones; the text you typed in `review` is
the right answer. Case, punctuation, filler words and digits versus number words don't count as
errors. Runs are saved to `%LOCALAPPDATA%\Wafl\bench\`. Once the app has downloaded GPU
support, the bench uses it too, so `--model parakeet-unified-gpu` works.

### Releases and updates

The other way to install is the Windows installer built with [Velopack](https://velopack.io):

```powershell
pwsh pack.ps1 -Version 0.1.0     # builds releases\Wafl.App-win-Setup.exe and the update packages
```

`Wafl.App-win-Setup.exe` installs for the current user without admin rights, into
`%LOCALAPPDATA%\Wafl.App\`, adds a Start menu entry and an Apps & Features entry (which
uninstalls it), and starts the app. It isn't code-signed, so Windows SmartScreen warns on first
run: **More info → Run anyway**. Settings, the glossary, models and the GPU runtime live in
`%APPDATA%` / `%LOCALAPPDATA%\Wafl\` as before, so they're shared with an `install.ps1`
copy; run only one of the two on a machine.

An installed copy updates itself from the repository's GitHub releases (see **Check for updates**
above). Pushing a version tag publishes a release: `.github/workflows/release.yml` runs the tests,
then `pack.ps1`, and uploads the installer, the full package and a delta against the previous
release.

```powershell
git tag v0.1.0
git push Wafl v0.1.0
```

To try an update without publishing, build two versions into one folder and point the app at it
with the `WAFL_UPDATE_FOLDER` environment variable before starting it.

## License

Wafl is open source under the [MIT License](./LICENSE).

It bundles third-party components under their own licences (MIT and Apache 2.0), listed with their
notices in [`THIRD-PARTY-NOTICES.txt`](./THIRD-PARTY-NOTICES.txt), which ships beside `Wafl.exe`.
The speech models it downloads are NVIDIA's Parakeet (CC BY 4.0), in
[sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx)'s ONNX conversion; the optional GPU support is
NVIDIA's CUDA runtime, cuBLAS and cuDNN, downloaded from NVIDIA under its terms.
