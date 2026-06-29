# Streaming transcription spike harness (card #14)

Throwaway measurement harness. **Not part of `Bishop.Flow.slnx`** — it never affects the app
build. Findings and the recommendation live in [`SPIKE_NOTES.md`](./SPIKE_NOTES.md).

## What it does

Captures (or loads) one audio clip, then runs two transcription strategies over the **same**
audio and prints a release→ready latency comparison:

- **Baseline** — one-shot decode of the whole clip on release (what the app does today).
- **Streaming** — re-transcribe the audio-so-far every 0.75 s while "recording", commit the
  stable prefix, and on release decode only the uncommitted tail.

## Prerequisites

- The app's model must already be downloaded: launch Bishop.Flow once. The harness reads it from
  `%LOCALAPPDATA%\Bishop\Flow\models\ggml-small.en.bin`.
- A working microphone (for live capture mode).

## Run

Live mic (press ENTER to start, speak ~5–8 s of normal dictation, ENTER to stop):

```
dotnet run --project spike/StreamingTranscriptionSpike
```

Or replay a fixed 16 kHz / mono WAV for repeatable runs:

```
dotnet run --project spike/StreamingTranscriptionSpike -- path\to\clip.wav
```

Run it a few times, then paste the `RESULTS` block into the results table in `SPIKE_NOTES.md`.
