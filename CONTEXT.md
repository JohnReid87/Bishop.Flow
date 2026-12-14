# Bishop Flow

A Windows tray app for local push-to-talk dictation: hold a key or mouse button, speak, and the
transcript is pasted into the focused app. Speech recognition runs entirely on-device — NVIDIA
Parakeet through sherpa-onnx by default, with Whisper as an option. .NET 10 WPF; tests are xUnit v3
with AwesomeAssertions, and `dotnet tool run slopwatch -- analyze` runs as a quality check.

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
  below. The glossary becomes its decoder prompt. The GPU, beam-search and backend settings apply to
  Whisper only.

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
