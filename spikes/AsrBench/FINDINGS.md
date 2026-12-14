# ASR model spike — findings (14 Dec 2026)

**Question:** is there a better local speech-recognition engine than Whisper for Bishop.Flow, on
(a) the home PC (Ryzen 7 5800X3D + RTX 4080) and (b) the work PC (Core Ultra 9 285, no dedicated GPU)?

**Short answer:** yes. **NVIDIA Parakeet (TDT 0.6B), run on the CPU through sherpa-onnx**, is the
recommended engine for both machines:

- On the CPU it is **about 6× faster** than Whisper Small, with **about half the errors**.
- At home it **beats Whisper Large v3 Turbo on the GPU** for clean and noisy speech. The cost is about
  190 ms more per clip (roughly 370 ms instead of 180 ms).

## Results

All figures are on 132 LibriSpeech *test-other* clips (33 speakers, each clip 2–15 s), under three
conditions. Every clip is padded with 200 ms of silence, as the app now does.

- **Clean:** the clip as recorded.
- **Fast:** the clip played at 1.3× speed.
- **Noisy:** white noise added at a 10 dB signal-to-noise ratio.

"Time" is the average per clip once the model is loaded, measured on the home PC. CPU runs used
8 threads, which roughly matches the work PC's 8 performance cores. Lower WER (word error rate) is
better.

| Engine | Runs on | WER clean | WER fast | WER noisy | Time per clip | Punctuation |
|---|---|---|---|---|---|---|
| **Parakeet TDT 0.6B v2** (int8) | CPU | **2.95%** | 5.05% | 6.21% | **372 ms** | good |
| **Parakeet Unified 0.6B** (int8) | CPU | 3.04% | **4.11%** | **5.36%** | 400 ms | often omits the final full stop |
| Parakeet TDT 0.6B Ultra (int8) | CPU | 4.20% | 6.07% | 10.18% | 378 ms | good (see note 1) |
| Cohere Transcribe 14-lang (int8) | CPU | **2.59%** | **3.89%** | **4.24%** | 1,147 ms | weak (few commas) |
| Qwen3-ASR 0.6B (int8) | CPU | 4.87% | 6.48% | 9.56% | 1,236 ms | good, but stray bad characters |
| Nemotron 3.5 streaming (int8) | CPU | 7.59% | 11.57% | 18.18% | 118 ms after release | none (see note 2) |
| *Whisper Large v3 Turbo, greedy (today's home setup)* | GPU | 3.89% | 4.56% | 6.88% | 182 ms | good |
| *Whisper Large v3 Turbo, beam search* | GPU | 3.84% | 4.56% | 6.97% | 246 ms | good |
| *Whisper Medium, beam search* | GPU | 5.18% | 7.01% | 8.62% | 466 ms | good |
| *Whisper Small, greedy* | CPU | 6.70% | 9.65% | 11.75% | 2,426 ms | good |
| *Whisper Small, beam search* | CPU | 6.30% | 8.75% | 12.28% | 2,464 ms | good |
| *Whisper Large v3 Turbo* (33-clip sample) | CPU | 4.32% | 4.68% | 7.37% | **10,282 ms** | good |

Notes:

1. **Parakeet Ultra** tidies dialect and filler into standard English. For example, *"didn't yo figger
   on doin some detectin"* came out as *"didn't you figure on doing some detectin'"*. This literal test
   set counts that as errors, so Ultra's score understates it for dictation. Its noisy result is still
   clearly worse.
2. **Nemotron** transcribes *while you speak*, so very little work is left after the key is released.
   Its accuracy and punctuation here are poor. Part of that may be my streaming setup, so it deserves
   one more look before being ruled out.
3. **Cohere Transcribe 2.0 Nano** (published 12 Dec) would not load in sherpa-onnx 2.0.4. Its
   decoder-cache format is newer than the package. Retry when a newer package ships.
4. **Whisper on the CPU** always processes a 30-second window, however short the clip. That is why
   Turbo takes about 10 s on the CPU regardless of clip length.

## What this means

### Work PC (no dedicated GPU)

- Whisper is a poor fit on the CPU: 2.4 s per clip for Small, 10 s for Turbo.
- I couldn't measure the Vulkan (integrated graphics) path from here, because this PC has no Intel GPU.
- Parakeet on the CPU is **about 3% WER in about 0.4 s** on this Ryzen. The Core Ultra 9 285's
  performance cores are faster per core, so the work PC should be similar or quicker.
- This is the clearest win of the spike.

**To confirm on the work PC:** check the log
(`%LOCALAPPDATA%\Bishop\Flow\logs\flow-*.log`) for which model is set, the
`Whisper inference backend:` line, and the `Transcribed N chars in X ms` timings. That gives today's
baseline to compare against.

### Home PC (RTX 4080)

- **Parakeet v2 on the CPU** makes about 25% fewer errors than today's Turbo setup on clean speech
  (2.95% vs 3.89%) and about 10% fewer on noisy speech. It is slightly worse on fast speech, and takes
  roughly 370 ms per clip instead of 180 ms.
- **Parakeet Unified** is better than Turbo in all three conditions (about 20% fewer errors overall),
  at about 400 ms per clip.
- **Cohere 14-lang** is the most accurate engine tested. Compared with Turbo it has about a third
  fewer errors on clean speech, 15% fewer on fast speech, and nearly 40% fewer on noisy speech. But it takes over 1 s per clip and punctuates
  poorly, so it isn't a fit as-is.
- **Running the newer models on the GPU (sherpa-onnx CUDA build) isn't viable yet:**
  - The int8 models get no GPU speed-up. Cohere on CUDA ran at the same 1.15 s as on the CPU.
  - It needs about 580 MB of cuDNN DLLs beside the exe, on top of the CUDA DLLs we already ship.
  - It stalled re-tuning cuDNN for every new clip length, and dictation clips are always different
    lengths.
  - A fair GPU test would use the **fp16** Parakeet v2 export (1.1 GB). That is the one follow-up
    worth doing if 370 ms feels too slow.

### Beam search (shipped in 529a0a2)

On Large v3 Turbo, beam search made no measurable difference (3.89% → 3.84% clean, 6.88% → 6.97%
noisy) and added about 65 ms per clip. On Small (CPU) it helped clean and fast speech a little.
**Recommendation: default it off.** Keep the checkbox so it can still be tried on real dictation.

## Recommendation

1. **Add a sherpa-onnx engine behind `ITranscriptionService`**, with Parakeet v2 as the first model
   and Parakeet Unified as an option. Keep Whisper selectable, so each machine can choose. Rough shape:
   - NuGet `org.k2fsa.sherpa.onnx` 2.0.4. CPU only, with no CUDA or cuDNN DLLs needed.
   - Download the model files (encoder, decoder, joiner, tokens, about 630 MB int8) on first run, as
     Whisper models are today. Per-file downloads avoid needing tar.bz2 extraction in .NET.
   - Offline recogniser: `ModelType = "nemo_transducer"`, `NumThreads` = performance-core count
     (`ProcessorTopology` already works this out). Take the result from `stream.Result.Text`.
   - The existing leading-punctuation stripping, Discord mode and audio conditioning all still apply.
   - **Glossary:** Parakeet has no Whisper-style prompt. The equivalent is sherpa-onnx's
     *hotwords* (`HotwordsFile` / `HotwordsScore`, which needs `modified_beam_search`). Verify that it
     works with NeMo TDT models before relying on it.
2. **Default beam search off** for Whisper (see above).
3. **Test on real dictation before switching defaults.** LibriSpeech is read audiobook speech, the
   "fast" condition also raises pitch, and the noise is synthetic. None of it is quite like fast or
   mumbled dictation. An opt-in "save my clips" setting would let your real dictation become the test
   set: it would keep the WAV and raw transcript locally, and you'd correct the transcripts later.
   `AsrBench` can then score every engine on your own voice.

## Reproducing

- Tool: `spikes/AsrBench`. Run it as `AsrBench <engine> --data <LibriSpeech/test-other> --models <dir>`.
  Engine names are listed in `Engines.cs`.
- `fetch.sh` downloads the models and test set. `run.sh` runs the full sequence.
- Raw per-clip results, including every hypothesis, are in `results/*.jsonl`.
- Whisper CUDA runs need `cudart64_13.dll`, `cublas64_13.dll` and `cublasLt64_13.dll` beside the exe.
  Copy them from the installed app folder.
