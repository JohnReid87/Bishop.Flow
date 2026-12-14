# Bishop.Flow

Local, offline push-to-talk dictation for Windows. Hold a key or mouse button, speak, and your
words are transcribed on-device and pasted into whatever app has focus. It runs
windowless in the system tray and starts with Windows.

No audio ever leaves your machine — transcription is done locally, with NVIDIA Parakeet (the
default) or Whisper.

## Tech stack

- **WPF** on `net10.0-windows` (`WinExe`, runs windowless in the tray)
- **[sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) 2.0.4** running NVIDIA Parakeet on the
  CPU — the default speech-to-text engine
- **[Whisper.net](https://github.com/sandrohanea/whisper.net) 1.9.1** as the alternative engine,
  with the CUDA, Vulkan, and CPU runtimes shipped
- **[NAudio](https://github.com/naudio/NAudio) 2.2.1** for microphone capture
- **[Hardcodet.NotifyIcon.Wpf](https://github.com/hardcodet/wpf-notifyicon) 2.0.1**
  for the system-tray icon
- **[Serilog](https://serilog.net/) 4.3.1** for logging
- **xUnit v3** on the **[Microsoft Testing Platform](https://learn.microsoft.com/dotnet/core/testing/microsoft-testing-platform-intro)** for tests

## Install

Bishop.Flow is installed from source with a single script.

**Prerequisites**

- Windows
- The [.NET SDK](https://dotnet.microsoft.com/download) (targets `net10.0`)
- A GPU is **not** needed — the default Parakeet engine runs on the CPU. An
  NVIDIA GPU only helps the optional Whisper model; on NVIDIA machines
  `install.ps1` downloads the pinned CUDA 13 redist DLLs it needs.

**Steps**

```powershell
git clone <repo-url> Bishop.Flow
cd Bishop.Flow
pwsh install.ps1
```

`install.ps1` publishes a self-contained, single-file `win-x64` executable to
`%LOCALAPPDATA%\Programs\Bishop.Flow\` (override with `-InstallDir`), creates a
Startup-folder shortcut so the app launches on login, and starts it in the tray.
Re-running republishes cleanly over an existing install. The installer stops with an
error if the publish is missing any speech-engine DLLs. `uninstall.ps1` reverses
it — stops the app, removes the install folder and both shortcuts, and (with
confirmation) deletes the app data.

On startup the app logs the engine's backend — `Parakeet inference backend: CPU (sherpa-onnx, …)`,
or for a Whisper model `Whisper inference backend: GPU (CUDA)` or `... CPU`. For Whisper, a
silent CPU fallback on a machine with an NVIDIA GPU almost always means the CUDA
redist DLLs are missing — re-run `install.ps1`. See the GPU notes in
[`CONTEXT.md`](./CONTEXT.md) for the details.

> Building by hand instead of using the script: `dotnet publish src/Bishop.Flow`
> with a self-contained `win-x64` profile. The script is the supported path.

## How it works

1. **Hold** the push-to-talk key (Right Windows key by default) or a mouse button
   (Mouse Button 4/5 or middle). A low-level keyboard or mouse hook detects the press.
2. **Capture** — NAudio records the clip while the key is held, from the system
   default microphone or a specific input device chosen in Settings.
3. **Transcribe** — a local model converts the audio to text. The default, NVIDIA
   Parakeet, runs on the CPU through sherpa-onnx on any machine. The Whisper model runs
   on the GPU (CUDA on NVIDIA, Vulkan on an Intel/AMD integrated GPU) when available and
   falls back to CPU otherwise. The model is warmed up at startup so the first
   dictation isn't slow.
4. **Glossary** — a list of terms biases transcription toward the correct spellings
   (e.g. .NET, MediatR, EF Core): Parakeet boosts them as hotwords while decoding, and
   Whisper is primed with them as a prompt.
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
The microphone, the glossary and the sounds apply live; for anything else the Save button
reads **Save & restart** and relaunches the app. The Status line shows what the
running model loaded on, and warns if Whisper ended up on the CPU. Settings are persisted to
`%APPDATA%\Bishop\Flow\settings\settings.json`.

| Setting | Default | What it does |
|---|---|---|
| `PushToTalkKey` | `0x5C` (Right Windows key) | Virtual-key code of the hold-to-talk key |
| `PushToTalkMouseButton` | _null_ (use the key) | `x1` (Mouse Button 4), `x2` (Mouse Button 5) or `middle` to hold a mouse button instead of the key |
| `MinimumClipDurationMs` | `300` | Clips shorter than this (ms) are ignored |
| `PasteLastTranscriptHotkey` | `Win+Alt+V` | Global shortcut that pastes the last transcript again into the focused app, e.g. after a paste landed in the wrong window. Needs at least one of Ctrl, Alt, Shift or Win; empty turns it off. If another app already owns the combination, a tray balloon says so |
| `Model` | `parakeet-unified` | Speech model (the model decides the engine) — see the [Models](#models) table below |
| `CpuInferenceThreads` | `0` (auto) | Threads CPU inference uses (Parakeet always; Whisper when on the CPU). `0` auto-detects the performance-core count on hybrid CPUs (falling back to the logical-processor count); a positive value overrides it. Ignored when transcription runs on the GPU. |
| `ShowRecordingIndicator` | `true` | Shows a pulsing dot beside the pointer while recording and transcribing |
| `PlaySounds` | `true` | Plays Windows' own *Speech On* / *Speech Off* sounds (from `%WINDIR%\Media`) when recording starts and stops. The start sound plays alongside recording rather than delaying it; on speakers the mic may catch it. Applies live |
| `DiscordModeEnabled` | `false` | The tray's Discord Mode toggle (see [Discord Mode](#discord-mode)) |
| `GlossaryEnabled` | `true` | The tray's **Use Glossary** toggle (see [Glossary](#glossary)) |
| `AudioDevice` | _empty_ (system default) | Input device to capture from. Empty follows the Windows default; otherwise the chosen device's name. Persisted by name, so it survives reconnects — if the saved device is absent it falls back to the default mic, and reselects automatically once reconnected. Applies on the next push-to-talk, no restart needed. |

### Models

Pick the model in Settings; the model decides the engine. A model downloads on first use.
Both are English (the multilingual `large-v3-turbo` weights are run English-only).

| Model | Engine | Best for |
|---|---|---|
| `parakeet-unified` | Parakeet (CPU) | **The default** — the most accurate on fast and noisy speech, ~0.4 s a clip on 8 CPU threads |
| `large-v3-turbo` | Whisper | Only worth it with an NVIDIA GPU: ~0.2 s a clip there, half Parakeet's time, though slightly less accurate. Very slow on a CPU |

In a Dec 2026 benchmark Parakeet beat every Whisper model on the CPU (Whisper Small: ~2.4 s a clip
at roughly twice the error rate) and matched or beat `large-v3-turbo` on an RTX 4080 for accuracy —
see `spikes/AsrBench/FINDINGS.md` on the `spike/asr-models` branch. (Those clips were
sentence-length; long paragraphs haven't been compared.) Whisper always tries CUDA, then Vulkan,
then the CPU, using greedy decoding. Beam search and a backend picker were removed: beam search gave
no accuracy gain. Parakeet v2 and Whisper
Tiny/Base/Small/Medium were dropped as a result; a saved setting naming one of them now loads
Parakeet Unified (logged at startup). Their downloaded files are left in
`%LOCALAPPDATA%\Bishop\Flow\models` and can be deleted by hand.

### Glossary

The glossary biases the transcriber toward domain terms it would otherwise
mis-spell. It ships with a set of common .NET terms and is editable from the
Settings window. It is stored at `%APPDATA%\Bishop\Flow\glossary\glossary.json`.

**Use Glossary** in the tray menu switches it on and off without a restart: the
model reloads in the background (about 2.5 s for Parakeet), and dictation keeps
working meanwhile. Turn it off when you don't need it — Parakeet is faster
without it. Glossary edits saved in Settings also apply without a restart.

- **Parakeet** boosts each term as a sherpa-onnx *hotword* during beam-search decoding, at a fixed
  strength (`ParakeetHotwords.Score`). In testing, stronger boosts started forcing glossary terms
  into ordinary speech, so it isn't configurable. Boosting can make the decoder repeat a term it
  already hears easily ("Claude Claude Claude"), so a glossary term repeated back to back is
  collapsed to one. Hotwords cost roughly 0.4 s a clip, so with an
  empty glossary Parakeet keeps the faster greedy decoder. Terms the model's tokenizer can't spell
  (e.g. `C#`, accented or non-Latin text) are skipped.
- **Whisper** is primed with the terms as a decoder prompt, which has a token budget; Settings
  shows how many terms fit.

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

Everything is driven from the tray icon's right-click menu:

- **Settings…** — open the settings window.
- **Copy last transcription** — put the most recent transcript back on the
  clipboard. Greyed out until the first dictation of the session produces text.
  (Win+Alt+V pastes it directly instead.)
- **Discord Mode** — toggle the casual-style rewrite (see above).
- **Use Glossary** — switch the glossary on or off, live (see [Glossary](#glossary)).
- **Verbose Logs** — toggle debug-level logging at runtime, without a restart.
  Debug logs include transcript text; normal logs never do.
- **Open logs folder** — open the logs folder in Explorer.
- **Quit** — exit the app.

The icon itself shows the state: idle, recording, transcribing, or downloading a
model (with progress in its tooltip).

### On-disk locations

| What | Path |
|---|---|
| Settings | `%APPDATA%\Bishop\Flow\settings\settings.json` |
| Glossary | `%APPDATA%\Bishop\Flow\glossary\glossary.json` |
| Speech models (cache) | `%LOCALAPPDATA%\Bishop\Flow\models\` |
| Logs (daily, 14 days kept) | `%LOCALAPPDATA%\Bishop\Flow\logs\` |

## Development

The solution is `Bishop.Flow.slnx` with two projects:

- `src/Bishop.Flow/` — the app, organised by domain (`Audio`, `Input`, `Pipeline`,
  `Transcription`, `Injection`, `Settings`, `Tray`, `Overlay`, `Startup`,
  `Infrastructure`)
- `tests/Bishop.Flow.Tests/` — xUnit tests, mirroring those folders

```powershell
dotnet tool restore
dotnet build
dotnet test
dotnet tool run slopwatch -- analyze
```

See [`CONTEXT.md`](./CONTEXT.md) for the architecture, workflow and conventions.

## License

Bishop.Flow is **not** open source. The source is published for viewing and
reference only — see [`LICENSE`](./LICENSE). All rights are reserved; you may not
use, copy, modify, or redistribute the code without express written permission.
