# Wafl — engineering context

A Windows tray app for local push-to-talk dictation: hold a key or mouse button, speak, and the
transcript is pasted into the focused app. Speech recognition runs entirely on-device — NVIDIA
Parakeet through sherpa-onnx, on the CPU or an NVIDIA GPU. [README.md](./README.md) is for people
using Wafl (installing, behaviour, settings, file locations); this file is for working on it: the
stack, building from source, the architecture, conventions and the release process.

## Priorities

- **It's a daily-driver tool for its author**, used all day for dictating into IDEs, terminals,
  chat and docs. Dictation latency and accuracy matter more than anything else; a regression in
  either is a real bug.
- **It must work well on two kinds of machine:** a desktop with an NVIDIA GPU, and a CPU-only
  machine with a modern hybrid Intel CPU (performance + efficiency cores, no discrete GPU). Each
  can be tuned differently through settings, but defaults should be good on both: the GPU model
  is the default wherever the GPU runtime is downloaded, the CPU model everywhere else.
- **Nothing leaves the machine.** No network calls on the dictation path; the only downloads are
  the speech models and, when asked for in Settings, the GPU runtime (both pinned, hash-verified).
- **MIT-licensed** (LICENSE, since Dec 2026). There are no outside contributors. Bundled
  components are credited in THIRD-PARTY-NOTICES.txt, which ships beside the exe: a new package
  (or one that changes licence) needs its entry there.

## Tech stack

- **WPF** on `net10.0-windows` (`WinExe`, no main window: it lives in the tray), published as a
  self-contained, single-file `win-x64` exe.
- **[sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) 2.0.4** running NVIDIA Parakeet: CPU
  natives from the NuGet package, its CUDA build downloaded as GPU support (see GPU runtime).
- **[NAudio](https://github.com/naudio/NAudio) 2.2.1** for microphone capture.
- **[Hardcodet.NotifyIcon.Wpf](https://github.com/hardcodet/wpf-notifyicon) 2.0.1** for the tray
  icon.
- **[Serilog](https://serilog.net/) 4.3.1** for logging; **SharpZipLib** to unpack the GPU runtime's
  `.tar.bz2`; **[Velopack](https://velopack.io)** for the installer and self-updates.
- **xUnit v3** on the
  [Microsoft Testing Platform](https://learn.microsoft.com/dotnet/core/testing/microsoft-testing-platform-intro),
  with AwesomeAssertions.

The solution is `Wafl.slnx`: `src/Wafl/` (the app, organised by domain: `Audio`, `Input`,
`Pipeline`, `Transcription`, `Injection`, `Settings`, `Tray`, `Overlay`, `Startup`,
`Infrastructure`, `Clips`), `tests/Wafl.Tests/` (mirroring those folders) and `tools/Wafl.Bench/`
(the speech benchmark).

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
   The foreground process is snapshotted at press, for Discord mode. Esc while the trigger is held
   raises `PttCancelled` (`EscapeCancelGate`, which swallows the whole Esc press); the mouse hook
   installs a keyboard hook too, for that alone. A cancel goes through the same ordered queue and
   calls `IAudioCaptureService.Cancel`, which discards the clip.
2. **Audio** (`Audio/`) — NAudio records 16 kHz mono while held. `CaptureClip` drops clips under
   the minimum duration, drops silent ones (no sample over the speech threshold; the app then shows
   a "didn't hear anything" balloon via `SilentRecording`, unless the live warning below already
   flagged that recording). While recording, `AudioCaptureService`
   raises `NotHearingChanged(true)` if nothing speech-level has arrived by `NoSpeechWarningAfter`
   (2 s of audio), and `false` once it does or the recording ends; it stops watching after the first
   speech. The overlay shows it as a grey, still ring with a label (`OverlayMetrics.WithLabel` widens
   the window on the side away from the pointer). trims silence, peak-normalises (capped
   gain) and pads 200 ms of silence either side.
3. **Transcription** (`Transcription/`) — `ILocalTranscriptionService`, implemented by
   `ParakeetTranscriptionService` (sherpa-onnx, CPU or CUDA). It downloads its model on first use,
   warms it at startup and serialises decodes.
   `TranscriptText` cleans the output. `DictationPipeline` then applies the user's replacements
   (`TranscriptReplacer`: one case-insensitive, whole-word, longest-first regex over all rules,
   rebuilt by the app when they're saved and read per dictation, `None` while switched off; a
   **Join** rule's output is wrapped in a `\u0001` marker that a second pass deletes with the spaces
   beside it, and a transcript that starts with one is injected with `joinsPrevious`, so
   `DictationSpacing` adds no continuation space), and
   `DiscordModeFormatter` restyles the result when Discord is focused. Saved clips keep the model's
   raw text. The pipeline keeps the last dictation in memory both ways: `LastTranscription` (as
   pasted, for Copy last transcription and Win+Alt+V) and `LastRawTranscription` (the model's text,
   which the tray's Add replacement… offers on the Words tab through `ReplacementWordPicker`, since
   that's what a rule's Replace side is matched against).
   **Replacement suggestions run after the paste, never before it.** `ParakeetTranscriptionService`
   keeps each dictation's decoded `OfflineStream` instead of disposing it (under the transcribe lock;
   a glossary swap or Dispose drops it, since it belongs to the old recognizer). After `Inject` (and
   the clip recorder), and only while **Suggest replacements** is on, the pipeline hands
   `TakeLastWords` to `IUnsureWordRecorder.RecordAsync`, which calls it on a pool thread: reading the
   native JSON (`SherpaResultJson`, `WordConfidence`), counting, the spell check and the save all
   happen there. `Suggestions/`: `UnsureWordRules` is the pure rule (under 70% in ≥2 dictations and
   ≥half its uses; a word is only stored once it's been unsure, and its sure uses are counted from
   then; capped at 1,000 words, least recently seen first); `ReplacementSuggestions` holds
   `unsure-words.json` in `%LOCALAPPDATA%\Wafl\suggestions`, spell-checks a word once, when it first
   meets the counts (`WindowsDictionary`, COM, created on the pool thread), and raises
   `SuggestionAdded` once per word for the app's balloon. What replacements and the glossary already
   cover is read live, so it's filtered out of `Current()` for the Words tab rather than stored.
   Words are dictation content: log them at Debug at most.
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
the cursor), `Settings/` (JSON-persisted settings, glossary and replacements, the settings window —
General and Words tabs in one resizable window whose page scrolls as a whole: the lists inside have
no height caps or scrollers of their own, since an inner ScrollViewer swallows the mouse wheel — and
its view-model), `Infrastructure/` (paths, Serilog, single-instance mutex, fatal-exception handler,
P-core detection), `Input/GlobalHotkey` (the Win+Alt+V "paste last transcript" chord), and
`Clips/` (opt-in saving of dictation clips for benchmarking: `DictationPipeline` hands each finished
dictation to `ClipRecorder` after the paste, which writes a `.wav` + `.json` pair through
`ClipLibrary` into `%LOCALAPPDATA%\Wafl\clips`, capped at 500 MB; clips with a
`reference` — the corrected text — are never pruned).

Settings live in `AppSettings` (the `settings.json` keys are its property names; README's table
names each by its label in the Settings window). They are read once at startup, with these live
exceptions: clip saving and replacements (read on each dictation),
the microphone (read on each press),
the start/stop sounds (`Audio/RecordingCues`, which follows the tray's Recording state and plays
`%WINDIR%\Media\Speech On/Off.wav` through `WindowsCuePlayer`), and the glossary, which `ILocalTranscriptionService.SetGlossaryAsync` swaps into the running model
(Parakeet builds a new recognizer in a few seconds and swaps it in while the old one keeps
serving). The tray's Use Glossary toggle and the Words tab (its terms and Use glossary checkbox)
both use it. Use Glossary / Use Replacements exist in both the tray and Settings; the app keeps them
in step (`TrayIconController.SetWordToggles`, `SettingsWindow.SetWordToggles`) so saving an open
window never undoes a tray toggle. Changing anything else saves and relaunches the app (`Startup/RelaunchCoordinator`);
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
dotnet test                              # ~830 tests, a few seconds (+~11 s for the real-model test; the GPU one skips: the test process doesn't activate the GPU runtime)
dotnet tool run slopwatch -- analyze     # must report 0 issues
pwsh install.ps1                         # publish + install + launch, to try a change for real
```

- **Run every check before calling work done:** build, the full test suite, and slopwatch.
- **`dotnet test` hides failure details.** To see why a test failed, run the test exe directly:
  `tests/Wafl.Tests/bin/Debug/net10.0-windows/Wafl.Tests.exe --filter-method "*Name"`
  (add `--show-live-output on` for test output).
- **Trying a change means reinstalling.** The app is single-instance: a `dotnet run` copy exits at
  once (with an "already running" balloon) while the installed app is running. `install.ps1` stops
  the running app, wipes `bin`/`obj`, republishes and relaunches it.
- **Logs** are in `%LOCALAPPDATA%\Wafl\logs\wafl-<date>.log` (14 days kept). Tray →
  Troubleshooting → Verbose logging turns on debug logging, which includes transcript text; Information level never logs
  transcripts.
- **Coverage and mutation testing:** `pwsh coverage.ps1` (needs the global
  `dotnet-reportgenerator-globaltool`) writes `TestResults/coverage-summary.json` and an HTML
  report; `pwsh mutation.ps1` runs Stryker.NET and writes `TestResults/mutation-summary.json`. Both
  are occasional health checks, not part of the everyday loop. Dec 2026: 94% line coverage, 92%
  mutation score; most surviving mutants are log lines.
- **Real-model test:** `ParakeetRealModelTests` runs the downloaded Parakeet model through live
  glossary swaps, on the synthetic clip in `tests/Wafl.Tests/Assets`. It hard-links the
  installed model files into a temp folder (never writing to the real one), and is skipped when the
  model hasn't been downloaded.
- **Startup log:** the first lines give the version (`Wafl 0.1.1 starting`) and what the model
  loaded on (`Parakeet inference backend: CPU (8 threads)` or `... NVIDIA GPU (CUDA)`).

### Benchmarking on real dictation

With **Save my dictation clips for benchmarking** on (`SaveClips`), every dictation is kept as a
test clip. `bench.ps1` runs `tools/Wafl.Bench` on them through the app's own
`ParakeetTranscriptionService`, so a change to transcription is measured as it ships. Measure
before and after any change to models, decoding or chunking.

```powershell
pwsh bench.ps1                    # the bench window: every command below as a button
pwsh bench.ps1 help               # every command and option
pwsh bench.ps1 clips              # how many clips are saved and reviewed
pwsh bench.ps1 review             # the review window: play each clip, see its unsure words, correct its text
pwsh bench.ps1 review --console   # the same in the terminal: Enter if right, or fixes (Roslin = Roslyn; new get = NuGet) or the full text
pwsh bench.ps1 run --label before # transcribe every clip with the model the app would pick
pwsh bench.ps1 run --model parakeet-unified --glossary --label cpu-glossary
pwsh bench.ps1 run --glossary --beam 4 --label wide-beam   # glossary beam width (the app: 2 on the GPU, 4 on the CPU)
pwsh bench.ps1 results            # every run so far, side by side
pwsh bench.ps1 uncertain          # words the model is unsure of, and how well that finds real mistakes
pwsh bench.ps1 compare            # other engines over every clip, then every engine scored
pwsh bench.ps1 review --disagreements   # second pass: only clips another engine disagrees on
```

A run reports speed (median, 95th percentile and slowest transcription, and the real-time factor)
over all clips, and the word error rate over the reviewed ones; the text typed in `review` is the
right answer. Case, punctuation, filler words and digits versus number words don't count as
errors. Runs are saved to `%LOCALAPPDATA%\Wafl\bench\`. The bench activates the same GPU runtime
as the app (see GPU runtime), so `--model parakeet-unified-gpu` works once it's downloaded. Each
clip's `.json` holds the model, backend, timings, transcript and, once reviewed, a `reference` with
the corrected text, or `unclear` for a clip nobody could say for sure (a mumble, a made-up word),
which every score leaves out (`ClipReview.ScoredReference`).

**Comparing other engines on your own dictation.** `compare` runs other engines through sherpa-onnx
(`OtherEngine`: Cohere Transcribe 14-lang, Qwen3-ASR 0.6B and Parakeet TDT v2, all int8, on the CPU
unless `--gpu`) over every clip they haven't done, downloading each model the first time to
`%LOCALAPPDATA%\Wafl\bench\models\` (unpacked by Windows' `tar`), and keeps their text in
`bench\compare\<engine>.json`. It then scores every engine, the app's text as dictated included,
on the reviewed clips. **References made by proof-reading the app's text favour the app**: where
the app's guess was plausible it became the answer, and a mumble or made-up word left as the app
wrote it counts against every other engine. So `review --disagreements` is a second pass over only
the clips another engine disagrees on, most disputed first (where all three disagree, the saved
text is likeliest to be wrong), its version shown beside the saved text with the differing
words highlighted and a **Use** button, and **Unclear** (Ctrl+U) for clips nobody can settle.
Clips every engine agrees on are very likely right and aren't revisited. Checked clips are kept in
`bench\compare\checked.json` (`SecondOpinions`), so the pass resumes. Whisper isn't included: it
needs its own runtime and process, and it trailed Parakeet in the Dec 2026 spike, whose harness
and LibriSpeech findings are on the `spike/asr-models` branch (`spikes/AsrBench`, `FINDINGS.md`).

`uncertain` scores each word with the model's confidence (`ParakeetTranscriptionService.TranscribeScoredAsync`,
`WordConfidence`) and lists the words replacement suggestions would offer: under `--below` (70%) in
`--min-clips` (2) clips and in half their uses, real words left out. It's the app's rule
(`UnsureWordRules`) with the thresholds open to tuning; change both together. Over reviewed clips it also shows,
for each threshold from 50% to 90%, how many words are flagged, how many of those are really wrong
and what share of all mistakes that catches, plus the mistakes the model was sure of.

With no command, `bench.ps1` opens `BenchWindow`: a button per command with the clip counts at the
top. Review windows open beside it; the measuring commands run one at a time on a worker thread,
their console output redirected into the window's pane (so a command must not read the console).
The bench's windows share `BenchTheme.xaml`, and `WindowHost` gives each its STA thread.

`review` opens a WPF window (`ReviewWindow`, on its own STA thread via `WindowHost`; its list and
saving are `ReviewSession`): every clip, oldest first, marked unreviewed, confirmed or corrected; the
selected clip plays at once, its text shows with words under `--below` highlighted (the model loads
in the background and each clip is scored when first shown), and an edit box holds the text to save.
Enter saves and moves to the next unreviewed clip. It's a developer tool in the bench only: it keeps its
own copy of the app's palette, and borrows the app's icon, dark title bar (`DarkTitleBar`) and mark
(`TrayIconImageFactory`) to look like part of Wafl. In `review --console`, fixes are whole-word and case-insensitive, an
empty right side deletes, and the result is shown for Enter to save.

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

- Work on `master`; the GitHub remote is named `Wafl` (`git push Wafl master`).
  Commit or push only when asked.
- Conventional-commit subjects (`feat:`, `fix:`, `chore:`, `docs:`, `test:`) in the imperative,
  with a body explaining why for anything non-trivial.
- Keep the docs true, in the same change. README.md is for users: a change to a setting, tray
  item or user-visible behaviour updates it, written for someone using the app (labels as the UI
  shows them, no class names). This file is for developers: architecture, workflow, build,
  release and internals go here.
- No task board: work is tracked in conversation. (The repo was once managed with a tool called
  Bishop; old commits mention "card N" — ignore them.)

### Gotchas

- The default push-to-talk key is **Right Windows**, swallowed by the keyboard hook — so global
  chords must be pressed with the left Windows key.
- The GPU model is only offered when `GpuRuntime.Activate` loaded the GPU runtime at startup (see
  below). Without the redirect, the CPU-only natives beside the exe accept a `cuda` provider and
  silently run on the CPU, so never offer the GPU model on anything but `GpuRuntime.IsAvailable`.
- Without `cudnn_conv1d_pad_to_nc1d=1` (`ParakeetTranscriptionService.CudaOptions`), the GPU model
  costs ~1.4 s a clip whatever its length: ONNX Runtime's default layout sends Parakeet's 1-D
  depthwise convolutions down a slow cuDNN path. Profile with `ProfilingFilePrefix` in the CUDA
  options file before blaming the GPU.
- sherpa-onnx hotwords have a narrow safe band. The bonus is per word piece, so a term the model
  already hears well (Claude, Azure, Risk) can be repeated: a real 24-term glossary at 3.5 gave
  "Claude Claude Claude Claude". `ParakeetHotwords.Score` is 3.0, and `CollapseRepeats` removes
  back-to-back repeats of a glossary term after decoding. 5+ floods ordinary speech with glossary
  terms. Benchmark with names and plain sentences, not just jargon, before changing it.
- Native DLLs can drop out of a single-file publish silently (the .NET 11 SDK did this to
  Whisper's, warning NETSDK1236), and leftovers from an older install hide it. Don't suppress that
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

- **Releases.** The release path is proven (15 Dec 2026): `v0.1.0`'s `Setup.exe` installed on the
  work machine over a Bishop Flow copy, and it updated itself to `v0.1.1` from GitHub (a 36 KB
  delta). v0.1.0 shipped under the old "All Rights Reserved" licence without the third-party
  notices; v0.1.1 fixed both.
- The glossary costs far more on the GPU (beam search's many small decoder calls). Dec 2026 bench on
  8 synthetic clips (2.5–18 s) using the real glossary, median / slowest: GPU greedy 141 / 245 ms,
  11.2% WER; GPU glossary at beam 4 (today) 3640 / 7854 ms, 5.9%; GPU beam 2 1582 / 3721 ms, 5.9%;
  GPU beam 1 879 / 2292 ms, 9.9% (loses most of the glossary's gain); CPU glossary beam 4
  1489 / 3241 ms, 5.9%; CPU beam 2 1014 / 2221 ms, 6.6%. So on a GPU machine the glossary is
  ~2.4x faster on the CPU model, or at beam 2 on the GPU, with no accuracy lost on this set; at 60 s,
  GPU beam 4 24.8 s, beam 2 12.4 s, CPU beam 4 11.1 s. **Done:** the GPU now uses beam 2
  (`ParakeetTranscriptionService.BeamWidthFor`), the CPU keeps 4. Confirm on real clips once some
  are reviewed (`bench.ps1 run --glossary --beam 4` vs the default). Splitting the model across
  devices (encoder on the GPU, beam search on the CPU) isn't possible through sherpa-onnx's API.
- Long clips on the GPU can fill the card's memory: in the benchmark, VRAM hit 15.9 of 16 GB and
  some 120 s clips took 4–10 s instead of ~1 s (300 s clips up to 50 s instead of ~3 s).
  `arena_extend_strategy=kSameAsRequested` (in `CudaOptions`) reduced it but didn't remove it; no
  spike was seen at 60 s. Splitting long clips into ≤60 s chunks would bound it, and would speed up
  the CPU model too. **Shelved (Dec 2026):** with hold-to-talk, dictations rarely pass 20–30 s, and
  never 60 s in practice. Revisit if the app gains a tap-to-start mode or users who dictate at length.
- **Transcribing while still talking, and tap to start / tap to stop.** Transcribing in chunks during
  the recording, so long dictations paste as soon as the key is let go; and a toggle mode for long
  dictation, which would need the chunking (CPU wait and the GPU memory spike above grow with
  length). Chunks cost accuracy: a word cut at a boundary is garbled, and the model loses the
  context across it (split in pauses, and measure on saved clips with the bench, before trusting it).
  **Shelved for the GPU (Dec 2026):** 179 clips, median 5.7 s, 90% under 19 s, longest 42 s; the GPU
  model transcribed them in a median 0.15 s and at most 0.39 s (a 40 s clip), so there's nothing
  to save. **Open for the CPU:** only 7 CPU clips so far, the slowest 1.2 s for 24 s of speech. The
  owner is saving clips at work (Core Ultra 9 285, CPU model) to see whether long dictations there
  wait long enough to be worth it; decide from those.
- **Questions at the end of a dictation lose their `?` (parked, Dec 2026).** Parakeet often leaves
  the final sentence unpunctuated, and `TranscriptText.EnsureTerminalPunctuation` then adds a full
  stop, even to a question. In 184 clips, question-like sentences mid-dictation all ended in `?`
  (9 of 9), but final ones only 18 of 27. Ideas, in order: measure whether more trailing silence
  than the 200 ms pad lets Parakeet punctuate the end itself (count unpunctuated endings and the
  final questions per pad length on the saved clips; references can't judge it, since scoring
  ignores punctuation); then, for what's left, add `?` instead of `.` when the sentence starts like
  a question (auxiliaries, modals, what/why/how/who; not when/where/which, which often start
  statements).
- **Replacement suggestions from the model's confidence (built Dec 2026; see Architecture).** The aim:
  learn which words Wafl keeps getting wrong without watching what the user types afterwards.
  sherpa-onnx 2.0.4's C# `OfflineRecognizerResult` doesn't expose per-token log-probabilities, but
  the native result has them: `SherpaOnnxGetOfflineStreamResultAsJson(stream.Handle)` (free with
  `SherpaOnnxDestroyOfflineStreamResultJson`) returns JSON whose `ys_log_probs` is filled for Parakeet
  under both greedy and modified beam search; the GPU runtime's DLL resolver covers Wafl's assembly
  too, so it reaches the same native library as the recognizer. A word's confidence = exp(min
  log-prob of its pieces), **skipping punctuation pieces** (the model is often unsure of a full stop,
  not the word). Findings behind the rule: on 152 clips (CPU model) 158 words fell under 70%, and
  requiring **≥2 clips and ≥50% of uses** left five, mostly real misses. Reviewing 65 clips found
  only 4 real mistakes and showed most low-confidence words are right (63 under 70%, 3 wrong), so
  the threshold alone is noise; **leaving out words the Windows spell checker accepts** fixes that,
  since the misses worth a replacement are invented spellings of the user's own jargon and names. On
  167 clips that left UberP alone at the default rule; with `--min-clips 1`, 69 one-off candidates
  became 8, nearly all invented spellings (VeloPack, UberP, brainstormed product names). CPU and GPU
  models' confidence differs (the GPU model flagged fewer), so retune on the model in use. Limits:
  confident mistakes are invisible ("NuGet" heard as "new get" scored ~92%; that's what Add
  replacement… is for), and a jargon word split in two ("Velo pack") is two real words, so it's
  never suggested. Next: watch what it suggests in everyday use before tuning further.
- Saved clips plus `bench.ps1` give a test set of real dictation. Use it to measure a cheaper GPU
  glossary, and any later model or decoding change, before and after.

## Building and installing from source

Users install from the release's `Setup.exe` (README → Install). From a clone, with the
[.NET 10 SDK](https://dotnet.microsoft.com/download):

```powershell
git clone https://github.com/JohnReid87/Wafl.git
cd Wafl
pwsh install.ps1
```

`install.ps1` is the one-command path from a fresh clone to a running, auto-starting install. It publishes a self-contained, single-file exe to
`%LOCALAPPDATA%\Programs\Wafl\` (a per-user, non-world-writable location; override with
`-InstallDir`), creates a Start menu shortcut, and launches the app. Autostart is the app's own:
`Infrastructure/AutoStart` keeps a per-user Run key entry (`Wafl`) in step with the
`StartWithWindows` setting at startup and on every save; `install.ps1` removes the Startup-folder
shortcut older installs made.
Re-running republishes cleanly over an existing install. `uninstall.ps1` reverses install.ps1's
side effects — resolving `InstallDir` the same way — by stopping the app, removing the install
folder, the Run key entry and the shortcuts, and (with confirmation) deleting the
`%APPDATA%\Wafl` and `%LOCALAPPDATA%\Wafl` app data. It stamps the build's version from
`git describe` (`0.1.1`, or `0.1.1-2-g3ad0900` past a tag) for the tray menu and log. Building by hand: `dotnet publish src/Wafl` self-contained for
`win-x64`; the script is the supported path, as it also checks the native DLLs made it.

Both kinds of copy share the same app data, so run only one of the two on a machine. An
`install.ps1` copy isn't installed to Velopack, so it shows no update UI.

### Installer and updates (Velopack)

The release path is a Velopack installer. `pack.ps1` publishes the same single-file build stamped
with a version and runs `vpk pack` (the CLI is a local tool pinned in `.config/dotnet-tools.json`
to the `Velopack` package's version; keep them in step), producing `Wafl.App-win-Setup.exe`, a
full package, a delta against the previous release when it's in the output folder, and the
releases index the update check reads. It isn't code-signed, so SmartScreen warns on first run.

**To release,** rename `## Unreleased` in `CHANGELOG.md` to the version and date (e.g.
`## 0.3.0 (16 Dec 2026)`), start a fresh empty `## Unreleased` above it, commit, and push a version
tag. `.github/workflows/release.yml` then runs the tests, downloads the previous release (for the
delta), runs `pack.ps1 -RequireReleaseNotes` and publishes a GitHub release with it. `pack.ps1`
passes the version's changelog section to `vpk pack --releaseNotes` (wrapped lines joined, since
GitHub shows a release's line breaks), and `vpk upload github` makes that the release's description;
with no section for the version the workflow fails before publishing. Installed copies only see full
releases, not pre-releases.

```powershell
git tag -a v0.3.0 -m "Wafl 0.3.0"
git push Wafl v0.3.0
```

**To try the installer or an update without publishing,** run `pwsh pack.ps1 -Version 0.1.0` (output
in `releases\`, gitignored) and run its `Setup.exe`; then pack a higher version into the same
folder and start the installed app with `WAFL_UPDATE_FOLDER` pointing at it.

- **Entry point.** `App.xaml` is a `Page`, not the `ApplicationDefinition`, and `App.Main` (the
  `StartupObject`) calls `VelopackApp.Build()…Run()` before WPF starts: the installer and updater
  run the exe with hook arguments, handled there and exited. Its uninstall hook removes the Run key
  entry. `vpk pack` checks that `Run()` is in `Main`.
- **Updates.** `Startup/AppUpdates` checks (1 min after start, then daily, while `CheckForUpdates`
  is on, or from the tray) and downloads through `IAppUpdateSource`; `VelopackUpdateSource` is the
  thin Velopack adapter (GitHub releases, or a local folder via `WAFL_UPDATE_FOLDER`).
  "Restart to update" hands over with `WaitExitThenApplyUpdates` and shuts down; otherwise Velopack
  applies a downloaded update on the next start. An `install.ps1` copy isn't "installed" to
  Velopack, so it shows no update UI.
- **Identity.** `pack.ps1`'s `PackId` (`Wafl.App`) names the install folder
  (`%LOCALAPPDATA%\Wafl.App\`) and the update feed. Changing it after a release ships strands
  installed copies. It isn't plain `Wafl` because that's the local data folder, and Velopack's
  uninstall deletes the whole install folder. App data stays in `%APPDATA%` /
  `%LOCALAPPDATA%\Wafl\`, outside the install folder Velopack replaces.

## Speech engines

The only engine is NVIDIA Parakeet Unified 0.6B through sherpa-onnx (`ParakeetTranscriptionService`),
in two exports (`ParakeetModel`): **`Cpu`**, the int8 export, and **`Gpu`**, the full-precision
export on CUDA (int8 gets no speed-up from CUDA). `SpeechModels` offers the GPU model, and makes it
the default, only when `GpuRuntime.IsInstalled`; a saved id that isn't offered (a retired Whisper
model, or the GPU model without its runtime) resolves to the default. Model files download per-file
from a Hugging Face repo pinned to an exact commit, each SHA-256-verified before it is moved into
place. The glossary becomes sherpa-onnx hotwords (`ParakeetHotwords`): a non-empty glossary switches
decoding to `modified_beam_search` with a generated `hotwords.txt` and a `bpe.vocab` derived from
`tokens.txt`, written beside the model. Beam width is 2 on the GPU and 4 on the CPU
(`BeamWidthFor`).

Glossary terms the model's tokenizer can't spell (e.g. `C#`, accented or non-Latin text) are
skipped. The glossary's costs and the beam-width measurements are under Open threads.

Whisper was removed in Dec 2026: Parakeet was faster on both CPU and GPU and matched or beat it for
accuracy (`spikes/AsrBench/FINDINGS.md` on the `spike/asr-models` branch). Old Whisper models
(`ggml-*.bin`) are left in `%LOCALAPPDATA%\Wafl\models` for users to delete by hand.

## GPU runtime

The NuGet package's natives beside the exe are CPU-only. On an NVIDIA machine (`NvidiaGpu`, which
runs `nvidia-smi`), Settings offers the GPU runtime (`GpuSupport` tracks the offer and download;
`GpuRuntimeDownloader` does it). It's downloaded from the publishers, each archive checked against
a pinned size and SHA-256, assembled in a `.partial` folder and moved into place only when
complete, in `%LOCALAPPDATA%\Wafl\gpu-runtime\<GpuRuntime.Build>\`:

- the CUDA 13 runtime and cuBLAS (`cudart64_13.dll`, `cublas64_13.dll`, `cublasLt64_13.dll`);
- cuDNN 9 (`cudnn*64_9.dll`);
- sherpa-onnx's CUDA build of the **same version** as the NuGet package: `onnxruntime.dll`,
  `onnxruntime_providers_cuda.dll`, `onnxruntime_providers_shared.dll` and `sherpa-onnx-c-api.dll`.
  That build runs the CPU model too. Bump `GpuRuntime.Build` and the pins in
  `GpuRuntimeDownloader.Archives` with the package; a new build's download removes the old one.

It lives outside the install folder so an app update (which replaces that folder) keeps it.
`GpuRuntime.Activate`, first thing at startup, loads it: `SetDllDirectory` to the runtime folder,
`NativeLibrary.Load` of its `sherpa-onnx-c-api.dll` by full path (so its `onnxruntime.dll` resolves
from the same folder, not the CPU one beside the exe), and a `DllImport` resolver on the sherpa-onnx
assembly that returns that handle. It must run before anything calls sherpa-onnx: a bound native
library stays bound for the process. A runtime downloaded mid-run takes effect after the restart
Settings offers ("Restart now", which also switches the saved model to the GPU one; every save
stores the chosen model explicitly). If loading fails, the error is logged and the CPU model is used.

`install.ps1` doesn't download the runtime; it only reports whether one is there. `<IncludeNativeLibrariesForSelfExtract>false</IncludeNativeLibrariesForSelfExtract>`
still keeps the CPU natives beside the exe as plain files.

The GPU model is configured with a CUDA options file the app writes beside it
(`cuda-options.txt`, passed as sherpa-onnx's `cuda:<path>` provider string); see the gotcha about
`cudnn_conv1d_pad_to_nc1d` above.
