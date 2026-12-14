# Bishop Flow — engineering context

A Windows tray app for local push-to-talk dictation: hold a key or mouse button, speak, and the
transcript is pasted into the focused app. Speech recognition runs entirely on-device — NVIDIA
Parakeet through sherpa-onnx by default, with Whisper as an option. User-facing behaviour, settings
and file locations are in [README.md](./README.md); this file is how the code is put together and
how to work on it.

## Priorities

- **It's a daily-driver tool for its author**, used all day for dictating into IDEs, terminals,
  chat and docs. Dictation latency and accuracy matter more than anything else; a regression in
  either is a real bug.
- **It must work well on two kinds of machine:** a desktop with an NVIDIA GPU, and a CPU-only
  machine with a modern hybrid Intel CPU (performance + efficiency cores, no discrete GPU). Each
  can be tuned differently through settings, but defaults should be good on both. Parakeet on the
  CPU is the default precisely because it is the best option on both.
- **Nothing leaves the machine.** No network calls on the dictation path; the only downloads are
  the speech models (pinned, hash-verified) and, at install, the CUDA redist.
- **Proprietary, view-only source** (see LICENSE). There are no outside contributors.

## Architecture

`App.xaml.cs` is the WPF host: it loads settings, builds the tray, and owns lifetimes.
`Startup/AppBootstrapper.cs` is the manual composition root (no DI container): it picks the speech
engine from the configured model and wires capture → transcription → injection into
`Pipeline/DictationPipeline`.

One dictation, end to end:

1. **Input** (`Input/`) — a low-level keyboard hook (`PushToTalkHook`) or mouse hook
   (`MousePushToTalkHook`) raises press/release on the UI thread. The hook handler only enqueues;
   the pipeline's background worker does the real work, because a slow hook callback makes Windows
   time the hook out and leaves the PTT key logically stuck (see `DictationPipeline` remarks).
   The foreground process is snapshotted at press, for Discord mode.
2. **Audio** (`Audio/`) — NAudio records 16 kHz mono while held. `CaptureClip` drops clips under
   the minimum duration, trims silence, peak-normalises (capped gain) and pads 200 ms of silence
   either side.
3. **Transcription** (`Transcription/`) — `ILocalTranscriptionService`, implemented by
   `ParakeetTranscriptionService` (sherpa-onnx, CPU) and `WhisperTranscriptionService`
   (Whisper.net). Each downloads its model on first use, warms it at startup and serialises decodes.
   `TranscriptText` cleans the output; `DiscordModeFormatter` restyles it when Discord is focused.
4. **Injection** (`Injection/`) — `TextInjector` pastes via clipboard + synthesised Ctrl+V and
   restores the clipboard; terminals (Windows Terminal, conhost) get the text typed as Unicode
   keystrokes instead, since they don't bind Ctrl+V. Clipboard writes carry the
   `ExcludeClipboardContentFromMonitorProcessing` / `CanIncludeInClipboardHistory` /
   `CanUploadToCloudClipboard` formats so transcripts stay out of Win+V history and cloud sync.
   `DictationSpacing` prefixes a space when a dictation continues the last one (same window,
   within 60 s, no other key or click — the PTT hook's `OtherInput` event resets it).

Around it: `Tray/` (icon state machine, menu, balloons — each service reports through its own
`TrayIconStateMachine.CreateSource()` and the highest-priority state wins, so an overlapping
recording isn't hidden by a transcription going idle), `Overlay/` (the pulsing recording dot at
the cursor), `Settings/` (JSON-persisted settings + glossary, the settings window and its
view-model), `Infrastructure/` (paths, Serilog, single-instance mutex, fatal-exception handler,
P-core detection), and `Input/GlobalHotkey` (the Win+Alt+V "paste last transcript" chord).

Settings are read once at startup, with three live exceptions: the microphone (read on each press),
the start/stop sounds (`Audio/RecordingCues`, which follows the tray's Recording state and plays
`%WINDIR%\Media\Speech On/Off.wav` through `WindowsCuePlayer`), and the glossary, which `ILocalTranscriptionService.SetGlossaryAsync` swaps into the running model
(Whisper rebuilds its processor instantly; Parakeet builds a new recognizer in ~2.5 s and swaps it
in while the old one keeps serving). The tray's Use Glossary toggle and glossary edits in Settings
both use it. Changing anything else saves and relaunches the app (`Startup/RelaunchCoordinator`);
the settings window's Save button turns into "Save & restart" when a change needs it
(`SettingsFormLogic.RequiresRestart`).

Code style: classes keep logic out of WPF/Win32 glue behind small seams (`ITextInjectionPlatform`,
`IStatusReporter`, `ITrayIconSurface`, `ICaptureDevice`, …) so it is unit-testable; the remaining
glue is marked `[ExcludeFromCodeCoverage]`. Pure form logic lives in static `*FormLogic` classes.
Comments explain *why*, including the measurement or incident behind a decision — keep that up when
changing behaviour.

## Working on it

```powershell
dotnet tool restore                      # slopwatch + Stryker (once per clone)
dotnet build
dotnet test                              # ~700 tests, a few seconds (+~11 s for the real-model test)
dotnet tool run slopwatch -- analyze     # must report 0 issues
pwsh install.ps1                         # publish + install + launch, to try a change for real
```

- **Run every check before calling work done:** build, the full test suite, and slopwatch.
- **`dotnet test` hides failure details.** To see why a test failed, run the test exe directly:
  `tests/Bishop.Flow.Tests/bin/Debug/net10.0-windows/Bishop.Flow.Tests.exe --filter-method "*Name"`
  (add `--show-live-output on` for test output).
- **Trying a change means reinstalling.** The app is single-instance: a `dotnet run` copy exits at
  once (with an "already running" balloon) while the installed app is running. `install.ps1` stops
  the running app, wipes `bin`/`obj`, republishes and relaunches it.
- **Logs** are in `%LOCALAPPDATA%\Bishop\Flow\logs\flow-<date>.log` (14 days kept). Tray →
  Verbose Logs turns on debug logging, which includes transcript text; Information level never logs
  transcripts.
- **Coverage and mutation testing:** `pwsh coverage.ps1` (needs the global
  `dotnet-reportgenerator-globaltool`) writes `TestResults/coverage-summary.json` and an HTML
  report; `pwsh mutation.ps1` runs Stryker.NET and writes `TestResults/mutation-summary.json`. Both
  are occasional health checks, not part of the everyday loop. Dec 2026: 94% line coverage, 92%
  mutation score; most surviving mutants are log lines.
- **Real-model test:** `ParakeetRealModelTests` runs the downloaded Parakeet model through live
  glossary swaps, on the synthetic clip in `tests/Bishop.Flow.Tests/Assets`. It hard-links the
  installed model files into a temp folder (never writing to the real one), and is skipped when the
  model hasn't been downloaded.
- **Benchmarking speech engines:** the `spike/asr-models` branch holds `spikes/AsrBench`, a console
  harness that scores engines for word-error rate and latency on synthetic clips, with the results
  that led to Parakeet in `FINDINGS.md`. Reuse it before changing models or decoding settings.

### Tests

- xUnit v3 on the Microsoft Testing Platform, with AwesomeAssertions (`.Should()`). Tests mirror
  the source folders. Production types are `internal`, visible to the tests via
  `InternalsVisibleTo`.
- Test classes are `public`, so internal types can't appear in a test method's signature (CS0051):
  pass ids/strings to `[Theory]` data and resolve inside the test.
- Tests must not touch the real machine: no real hooks, keystrokes, audio devices or model loads.
  Use the seams. Temp files go under `Path.GetTempPath()` and are cleaned up in `Dispose`.
- No test creates a WPF window. To check a layout change without reinstalling, a throwaway test
  can render the window off-screen: on an STA thread, `new App().InitializeComponent()`, point the
  private static `Application._resourceAssembly` at the app assembly (for `pack://` resources),
  show the window off-screen and save it with `RenderTargetBitmap`. Delete the test afterwards.

### Conventions

- Work on `master`; the GitHub remote is named `Bishop.Flow` (`git push Bishop.Flow master`).
  Commit or push only when asked.
- Conventional-commit subjects (`feat:`, `fix:`, `chore:`, `docs:`, `test:`) in the imperative,
  with a body explaining why for anything non-trivial.
- When a setting, tray item or user-visible behaviour changes, update README.md's tables in the
  same change; when architecture or workflow changes, update this file.
- No task board: work is tracked in conversation. (The repo was once managed with a tool called
  Bishop; old commits mention "card N" — ignore them.)

### Gotchas

- The default push-to-talk key is **Right Windows**, swallowed by the keyboard hook — so global
  chords must be pressed with the left Windows key.
- Whisper's CUDA backend needs the CUDA 13 redist DLLs beside the exe (see below); a CPU fallback on
  an NVIDIA box almost always means they're missing.
- sherpa-onnx hotwords have a narrow safe band. The bonus is per word piece, so a term the model
  already hears well (Claude, Azure, Risk) can be repeated: a real 24-term glossary at 3.5 gave
  "Claude Claude Claude Claude". `ParakeetHotwords.Score` is 3.0, and `CollapseRepeats` removes
  back-to-back repeats of a glossary term after decoding. 5+ floods ordinary speech with glossary
  terms. Benchmark with names and plain sentences, not just jargon, before changing it.
- Whisper's native DLLs are published by the `PublishWhisperNativesBesideExe` target in the csproj.
  Without it, the .NET 11 SDK's single-file publish silently drops them (warning NETSDK1236), and
  only a machine with leftovers from an older install still runs Whisper. Don't suppress that
  warning. `install.ps1` clears the old `runtimes` folder before publishing and stops if any of
  the native files it lists in `RequiredNativeFiles` is missing afterwards.
- Source files use CRLF; git warnings about LF→CRLF on commit are harmless.

- The push-to-talk press handler runs inside the low-level hook callback. Keep anything it calls
  cheap: the Discord foreground check is skipped unless Discord mode is on, and resolves the process
  with `QueryFullProcessImageName` (not `Process.ProcessName`, which snapshots every process).
- A UI-thread exception no longer exits the app: `FatalExceptionHandler.HandleRecoverable` logs it
  and carries on, unless more than 3 arrive within a minute. Startup and background-thread failures
  are still fatal.
- If the Parakeet model fails to load, its files are hash-checked; damaged ones are deleted and
  re-downloaded once (`RemoveDamagedFiles`). Launch only checks sizes, to keep startup fast.

## Open threads

- If Parakeet keeps holding up in daily use, remove Whisper entirely: `WhisperTranscriptionService`,
  the CUDA/Vulkan runtimes, the install-time redist download and the CPU-fallback diagnostics.
- An opt-in "save my clips" setting, to build a test set of real dictation and score engines and
  decoding settings on it rather than on synthetic speech.

## Install & autostart

`install.ps1` at the repo root is the one-command path from a fresh clone to a running,
auto-starting install. It publishes a self-contained, single-file exe to
`%LOCALAPPDATA%\Programs\Bishop.Flow\` (a per-user, non-world-writable location; override with
`-InstallDir`), creates a Startup-folder shortcut for autostart-on-login, and launches the app.
Re-running republishes cleanly over an existing install. `uninstall.ps1` reverses install.ps1's
side effects — resolving `InstallDir` the same way — by stopping the app, removing the install
folder and both shortcuts, and (with confirmation) deleting the `%APPDATA%\Bishop\Flow` and
`%LOCALAPPDATA%\Bishop\Flow` app data.

## Speech engines

The model chosen in Settings decides the engine (`SpeechModels.FromId`, switched on in
`AppBootstrapper.CreateTranscription`):

- **Parakeet** (`ParakeetModel`, the default) — NVIDIA NeMo TDT models run on the **CPU** through
  sherpa-onnx (`ParakeetTranscriptionService`). Model files download per-file from a Hugging Face
  repo pinned to an exact commit, each `.onnx` SHA-256-verified before it is moved into place. No
  CUDA, cuDNN or Vulkan runtime is involved; the NuGet package is CPU-only by design (the CUDA build
  gave the int8 models no speed-up in benchmarking). The glossary becomes sherpa-onnx hotwords
  (`ParakeetHotwords`): a non-empty glossary switches decoding to `modified_beam_search` with a
  generated `hotwords.txt` and a `bpe.vocab` derived from `tokens.txt`, written beside the model.
- **Whisper** (`WhisperModel`, only `large-v3-turbo` is offered) — Whisper.net with the GPU runtimes
  below, always probing CUDA → Vulkan → CPU with greedy decoding (the backend picker and beam
  search were removed: Whisper is only worth using on an NVIDIA GPU, and beam search gave no accuracy
  gain). The glossary becomes its decoder prompt.

## GPU acceleration (CUDA & Vulkan) — Whisper only

The app ships three Whisper runtimes — CUDA, Vulkan, and CPU. Whisper.net probes them in
`CUDA → Vulkan → CPU` order (`RuntimeOptions.RuntimeLibraryOrder`, set in
`WhisperTranscriptionService` before the native load): NVIDIA boxes get CUDA, machines without an
NVIDIA GPU fall through to the Intel/AMD integrated GPU via Vulkan, and CPU is the guaranteed
fallback on every machine.

Vulkan is zero-install — its loader ships with the graphics driver, so there is no redist to
download. Only CUDA needs the redist step below.

CUDA works out of the box without a separate CUDA Toolkit install:

- `Bishop.Flow.csproj` sets `<IncludeNativeLibrariesForSelfExtract>false</IncludeNativeLibrariesForSelfExtract>`,
  so single-file publish keeps the Whisper native libs on disk rather than self-extracting them to
  a temp dir. They publish under `runtimes\<rid>\` (the CUDA build at
  `runtimes\cuda\win-x64\ggml-cuda-whisper.dll`), not flat beside the exe.
- On an NVIDIA machine (gated on `nvidia-smi`), `install.ps1` downloads, SHA256-verifies, and
  extracts the pinned **CUDA 13** redist DLLs (`cudart64_13.dll`, `cublas64_13.dll`,
  `cublasLt64_13.dll`) **beside the exe**. Whisper.net loads `ggml-cuda-whisper.dll` from its
  `runtimes\cuda\win-x64\` folder but resolves its cuBLAS/cudart imports via the default DLL search
  path, which includes the exe directory — so the redist must be 13.x (the native lib imports
  `cublas64_13.dll`) and must sit beside the exe. A 12.x redist, or none, leaves CUDA unable to
  load and the app silently falls back to CPU.

On startup the app logs the resolved backend — `Whisper inference backend: GPU (CUDA)`,
`GPU (Vulkan)`, or `CPU` — and the same value is shown in the Settings window. If it loads CPU on a
machine that has an NVIDIA GPU, it logs a warning naming the missing redist DLLs and pointing at
`install.ps1` — a silent CPU fallback on a CUDA box almost always means those DLLs are absent.
