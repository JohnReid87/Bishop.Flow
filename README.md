# Bishop.Flow

Local, offline push-to-talk dictation for Windows. Hold a key, speak, and your
words are transcribed on-device and pasted into whatever app has focus. It runs
windowless in the system tray and starts with Windows.

No audio ever leaves your machine — transcription is done locally with Whisper.

## Tech stack

- **WPF** on `net10.0-windows` (`WinExe`, runs windowless in the tray)
- **[Whisper.net](https://github.com/sandrohanea/whisper.net) 1.9.1** for local
  speech-to-text, with the CUDA, Vulkan, and CPU runtimes shipped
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
- An NVIDIA GPU is **optional** — `install.ps1` auto-downloads the pinned CUDA
  13 redist DLLs on NVIDIA machines, and CPU is the guaranteed fallback
  everywhere else.

**Steps**

```powershell
git clone <repo-url> Bishop.Flow
cd Bishop.Flow
pwsh install.ps1
```

`install.ps1` publishes a self-contained, single-file `win-x64` executable to
`%LOCALAPPDATA%\Programs\Bishop.Flow\` (override with `-InstallDir`), creates a
Startup-folder shortcut so the app launches on login, and starts it in the tray.
Re-running republishes cleanly over an existing install. `uninstall.ps1` reverses
it — stops the app, removes the install folder and both shortcuts, and (with
confirmation) deletes the app data.

On startup the app logs `Whisper inference backend: GPU (CUDA)` or `... CPU`. A
silent CPU fallback on a machine with an NVIDIA GPU almost always means the CUDA
redist DLLs are missing — re-run `install.ps1`. See
[`CONTEXT.md`](./CONTEXT.md) and the GPU notes in
[`CLAUDE.md`](./CLAUDE.md) for the details.

> Building by hand instead of using the script: `dotnet publish src/Bishop.Flow`
> with a self-contained `win-x64` profile. The script is the supported path.

## How it works

1. **Hold** the push-to-talk key (Right Windows key by default). A low-level
   keyboard hook detects the press.
2. **Capture** — NAudio records the clip while the key is held, from the system
   default microphone or a specific input device chosen in Settings.
3. **Transcribe** — a local Whisper model converts the audio to text, running on
   the GPU (CUDA on NVIDIA, Vulkan on an Intel/AMD integrated GPU) when available
   and falling back to CPU otherwise. The model is warmed up at startup so the
   first dictation isn't slow.
4. **Glossary** — a list of terms primes Whisper's decoder toward the correct
   spellings (e.g. .NET, MediatR, EF Core) before transcription.
5. **Inject** — the transcribed text is placed on the clipboard and a synthesized
   Ctrl+V pastes it into the focused app; the previous clipboard contents are
   restored a moment later.

Clips shorter than the minimum duration are ignored, so a stray tap of the key
does nothing. Leading and trailing silence is trimmed from each clip before it
reaches Whisper.

## Settings

Open **Settings** from the tray icon's menu to configure the app. The window is
resizable, with a glossary editor that grows to fill it. Settings are persisted
to `%APPDATA%\Bishop\Flow\settings\settings.json`.

| Setting | Default | What it does |
|---|---|---|
| `PushToTalkKey` | `0x5C` (Right Windows key) | Virtual-key code of the hold-to-talk key |
| `MinimumClipDurationMs` | `300` | Clips shorter than this (ms) are ignored |
| `Model` | `small.en` | Whisper model — see the [Models](#models) table below |
| `CpuInferenceThreads` | `0` (auto) | Threads Whisper's CPU inference uses. `0` auto-detects the performance-core count on hybrid CPUs (falling back to the logical-processor count); a positive value overrides it. Ignored when transcription runs on the GPU. |
| `AudioDevice` | _empty_ (system default) | Input device to capture from. Empty follows the Windows default; otherwise the chosen device's name. Persisted by name, so it survives reconnects — if the saved device is absent it falls back to the default mic, and reselects automatically once reconnected. Applies on the next push-to-talk, no restart needed. |

### Models

Pick the Whisper model in Settings. All models are pinned to English (the
multilingual `large-v3-turbo` weights are run English-only).

| Model | Best for |
|---|---|
| `tiny.en` | Fastest, lowest accuracy |
| `base.en` | Balanced speed and accuracy |
| `small.en` | Accurate yet CPU-friendly — the **default**, downloaded as the `q5_1` quantized variant |
| `medium.en` | High accuracy; slowest, best on a GPU |
| `large-v3-turbo` | **Recommended on GPU** — near-large accuracy with a distilled decoder |

### Glossary

The glossary primes the transcriber toward domain terms it would otherwise
mis-spell. It ships with a set of common .NET terms and is editable from the
Settings window; the term count and a token-budget hint are shown there. It is
stored at `%APPDATA%\Bishop\Flow\glossary\glossary.json`.

### Discord Mode

Discord is a lowercase, punctuation-light place — typing perfectly cased,
fully-punctuated sentences there reads stiff. **Discord Mode** rewrites each
dictation to that casual style: everything is lowercased and `.`/`,` are
stripped (a decimal point or thousands separator between digits, like `3.5` or
`1,000`, is kept, and `?`/`!` are left alone since they carry tone).

Toggle it from the tray icon's menu. It's **window-aware** — the transform only
fires while a Discord client (stable, Canary, or PTB) is the foreground window,
so it's a no-op in every other app. Because leaving it on is harmless elsewhere,
the toggle is **persisted** and survives a restart (`DiscordModeEnabled` in
`settings.json`).

It does not apply to Discord open in a browser (the detection keys off the
desktop client's process name).

### Tray menu

Everything is driven from the tray icon's right-click menu:

- **Settings** — open the settings window.
- **Copy last transcription** — put the most recent injected transcript back on
  the clipboard. Greyed out until the first dictation of the session produces
  text.
- **Verbose Logs** — toggle debug-level logging at runtime, without a restart.
- **Discord Mode** — toggle the casual-style rewrite (see above).
- **Exit** — quit the app.

### On-disk locations

| What | Path |
|---|---|
| Settings | `%APPDATA%\Bishop\Flow\settings\settings.json` |
| Glossary | `%APPDATA%\Bishop\Flow\glossary\glossary.json` |
| Whisper models (cache) | `%LOCALAPPDATA%\Bishop\Flow\models\` |

## Development

The solution is `Bishop.Flow.slnx` with two projects:

- `src/Bishop.Flow/` — the app, organised by domain (`Audio`, `Input`,
  `Transcription`, `Injection`, `Settings`, `Tray`, `Infrastructure`)
- `tests/Bishop.Flow.Tests/` — xUnit tests

```powershell
dotnet build
dotnet test
```

## License

Bishop.Flow is **not** open source. The source is published for viewing and
reference only — see [`LICENSE`](./LICENSE). All rights are reserved; you may not
use, copy, modify, or redistribute the code without express written permission.
