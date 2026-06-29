# Spike notes — streaming transcription while recording (card #14)

## Question

Can we cut *perceived* latency (key-release → text injected) by transcribing audio **as it
streams in** during recording — like Wispr Flow — so that on release most inference is already
done and only the tail remains, instead of starting cold on release?

## Key finding (the one that drives everything)

**Whisper.net 1.9.1 exposes no streaming / online / partial-decode API.** Every processing
entry point takes a *complete* buffer and decodes it to the end:

| Member | Signature | Behaviour |
|---|---|---|
| `WhisperProcessor.Process(Stream)` | whole WAV stream | decodes to EOF |
| `WhisperProcessor.Process(float[])` / `Process(ReadOnlySpan<float>)` | whole sample array | decodes to end |
| `WhisperProcessor.ProcessAsync(ReadOnlyMemory<float>)` / `ProcessAsync(float[])` / `ProcessAsync(Stream)` | whole buffer | yields segments, then completes |

(Confirmed against the installed package XML doc, `Whisper.net.xml` members
`M:Whisper.net.WhisperProcessor.Process*` / `ProcessAsync*`.)

There is **no** "push more samples into an existing decode and get incremental partials" call.
The underlying whisper.cpp is a 30-second-window encoder/decoder, not an online/streaming model.

**Therefore "transcribe while recording" can only be implemented as repeated re-transcription
of the audio-so-far** — exactly the whisper.cpp `stream` example pattern:

1. While recording, every *N* ms re-run inference over the audio captured so far.
2. **Commit a stable prefix.** Whisper rewrites recent words as more context arrives, so a
   prefix is only "final" once consecutive passes agree on it (LocalAgreement-2). The harness
   commits at the **segment** level and never trusts the last (still-growing) segment of a pass.
3. **On release, transcribe only the uncommitted tail** — the few seconds since the last commit.
   That short tail decode is the latency the user actually feels.

The library does provide the two primitives that make the tail trick viable:
`WithOffset(TimeSpan)` / `WithDuration(TimeSpan)` to bound the processed window, and Silero VAD
helpers for chunk boundaries — but the core loop is still "re-decode repeatedly".

## The prototype (throwaway — now removed)

A standalone console harness (`spike/StreamingTranscriptionSpike/`, deliberately kept out of
`Bishop.Flow.slnx`) was built to measure this. It reused the app's downloaded `ggml-small.en.bin`
and mirrored the capture format (16 kHz / 16-bit / mono) and the app's greedy, English,
warm-processor configuration. It captured (or loaded) one clip, then ran **both** strategies over
the *same* audio for an apples-to-apples comparison:

- **Baseline** — what ships today: on release, one-shot `ProcessAsync` over the whole clip.
- **Streaming** — reveal the clip in real-time `0.75 s` steps, re-transcribe each step, commit
  the agreed prefix; on release, time only the uncommitted tail decode.

It reported release→ready latency for each, the saving, how much was committed before release,
the per-pass cost, and total inference CPU spent *during* recording (the price of streaming).

The harness was deleted once the spike concluded — it is preserved in git history at commit
`9bb22b5` if it ever needs to be resurrected (e.g. to capture GPU numbers).

## Measurement methodology

- Latency measured is **release → transcript ready** (the clipboard/Ctrl+V inject is identical
  for both strategies, so it is excluded — it would add the same constant to each).
- The native path is warmed once before timing, matching the app's warm processor.
- Same captured audio feeds both strategies, so any difference is the algorithm, not the input.
- The streaming loop sleeps in real time between steps to simulate genuine audio arrival pacing.

## Results — measured

Captured by running the harness on a real machine (CPU-fallback backend) with an 8 s spoken
clip. The machine had no capable CUDA GPU, so Whisper.net fell back to CPU — i.e. these are the
worst-case-but-very-common numbers for users without a supported GPU.

| Backend | Clip | Baseline release→ready | Streaming release→ready | Saved | % committed at release | Passes | Avg pass time | Pass < 750 ms? |
|---|---|---|---|---|---|---|---|---|
| CPU (fallback) | 8.00 s | 3728 ms | 3761 ms | **−33 ms (−1 %)** | **0 %** | 10 | **3455 ms** | **no (≈4.6× too slow)** |

- Total inference burned **during** recording: **34 548 ms** (≈4.3× the 8 s clip duration).
- Transcripts matched exactly — but only because *nothing* committed, so streaming effectively
  did a one-shot tail decode of the whole clip.

### What the numbers say

1. **On CPU, streaming is strictly worse.** It saved nothing (−33 ms), spent ~34.5 s of CPU
   re-decoding to do it, and each pass (3455 ms) is ~4.6× slower than the 750 ms step — it can
   never keep up with real-time, so it falls further behind the longer you talk.
2. **0 % committed is structural, not just a tuning miss.** A short single-sentence utterance
   comes back as *one* Whisper segment, and LocalAgreement deliberately never commits the last
   (still-growing) segment — so segment-level commit can commit nothing for typical dictation.
   Making streaming pay off for short clips would require **word/token-level** commit
   (`WithTokenTimestamps` + per-word agreement), which is materially more complex and still
   bounded by the per-pass cost above.
3. **The real latency lever on this machine is the backend, not streaming.** The 3.7 s baseline
   is the CPU fallback being slow; the fix for that is the GPU path (card #13, when a capable GPU
   is present) or a smaller/faster model — not overlapping inference with recording.

### Can GPU change this? (RTX 4080 present, but CUDA not engaging)

The test machine has an RTX 4080, yet both the harness *and the shipping app* ran on **CPU** —
the app log shows `Whisper inference backend: CPU`. Root cause: `Whisper.net.Runtime.Cuda.Windows`
ships the CUDA whisper build (`runtimes/cuda/win-x64/ggml-cuda-whisper.dll`, ~147 MB) but **not**
the CUDA 12 runtime libraries it links against (`cudart64_12.dll`, `cublas64_12.dll`,
`cublasLt64_12.dll`). With no CUDA Toolkit installed and those DLLs not on `PATH`, the CUDA
library fails to load and Whisper.net silently falls back to CPU. To get GPU numbers: install the
CUDA 12.x runtime (or place those three DLLs beside the exe), restore the harness from commit
`9bb22b5`, and re-run — it auto-detects and will log `GPU (CUDA)`.

Crucially, **GPU would not rescue streaming**:

- GPU speeds up the baseline *and* the streaming re-decode passes by the same factor, so the
  *absolute* latency streaming can hide (`baseline − tail`) shrinks with it. On a 4080 the one-shot
  baseline should fall to ~a few hundred ms; saving ~100–200 ms of that by running the GPU
  continuously during recording is below the perceptibility threshold for a press-and-release action.
- It does **not** fix the structural 0 %-committed problem (still needs word-level commit).
- It flips streaming from "can't keep up real-time" to "feasible" — but feasible ≠ worthwhile.

The unrealized GPU path (card #13 not engaging here) is therefore the actual latency win, and
realizing it makes streaming *less* justified, not more.

## Tradeoffs

| Dimension | One-shot (today) | Streaming |
|---|---|---|
| Release→ready latency | Full-clip decode | Tail decode only (potentially much lower) |
| CPU/GPU while recording | ~zero | Continuous re-decode; grows with clip length |
| Implementation complexity | Trivial (already shipped) | Commit/LocalAgreement logic, window math, VAD seams, concurrency with capture |
| Accuracy | Whisper sees full context once | Risk of seam errors + committed-prefix mistakes that can't be revised |
| Battery / thermals | Negligible | Meaningfully worse on laptops |
| Failure modes | One | Many (partial drift, premature commit, real-time overrun) |

## Recommendation

**Do NOT pursue streaming.** The measured evidence is decisive against it:

1. **No win, large cost.** On the CPU-fallback path (a very common user configuration) streaming
   saved *nothing* (−33 ms) while burning ~34.5 s of inference for an 8 s clip and falling ~4.6×
   behind real-time. It is strictly worse, not a tradeoff.
2. **Doesn't fit short dictation.** Segment-level commit can't commit a one-segment utterance, so
   the whole premise (most inference done before release) never materialises for typical
   dictation lengths. Fixing that needs word/token-level commit — more complexity — and the
   per-pass cost still gates whether it can keep up.
3. **The latency it targets is better won elsewhere.** Cards #12 (in-memory + warm processor) and
   #13 (GPU) already took the cheap, low-risk latency. The remaining slowness in these numbers is
   the CPU fallback; the lever there is GPU availability or a smaller/faster model — not
   overlapping inference with recording.

**Only revisit if all of these become true:** the GPU path is confirmed in use and *still* too
slow on representative clips, word-level commit is implemented (not segment-level), and a
re-measure shows average pass time comfortably under the step on the target hardware **and** a
large, consistent release→ready saving. Absent that, the one-shot path stays the right design.

## Follow-ups to consider

- **The real latency win is just enabling the GPU path** (≈3.7 s → a few hundred ms), which is
  currently unrealized only because this machine lacks the CUDA 12 runtime DLLs — a *local*
  environment fix (install CUDA Toolkit 12.x, or place `cudart64_12` + `cublas64_12` +
  `cublasLt64_12` beside the exe), **not** a code defect. Card #13's code is correct.
  - *(Product decision, only if GPU-out-of-the-box matters for other users)* `feature`: bundle the
    CUDA 12 runtime DLLs in the installer so GPU users don't all hit the silent CPU fallback.
    Not needed for a single-developer setup.
- ~~`feature`: production streaming path~~ — **not recommended**; the measurements rule it out
  (see above). Revisit only if every condition in the Recommendation is met.
- `chore`: extend the app's latency log to measure true **release→inject** (capture + transcribe
  + inject), not just the transcription stopwatch, so future latency work has a real baseline.
- `feature` / `spike`: the bigger latency lever surfaced here is the **CPU-fallback baseline**
  (3.7 s for 8 s of audio). Worth a card to confirm the GPU path actually engages on target
  hardware, and/or evaluate a smaller/faster model for CPU-only machines.
