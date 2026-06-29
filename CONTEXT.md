# bishop.flow

> See [.bishop/BISHOP_CONTEXT.md](./.bishop/BISHOP_CONTEXT.md) — Bishop CLI reference and live workspace state for LLM agents.

<!-- Add a description of this workspace here: what it is, who uses it, and
     the conventions a contributor (human or LLM) needs to know. -->

## Install & autostart

`install.ps1` at the repo root is the one-command path from a fresh clone to a running,
auto-starting install. It publishes a self-contained, single-file exe to `C:\Tools\Bishop.Flow\`,
creates a Startup-folder shortcut for autostart-on-login, and launches the app. Re-running
republishes cleanly over an existing install.

## GPU acceleration (CUDA)

The app ships both the CUDA and CPU Whisper runtimes. Whisper.net probes CUDA first and falls
back to CPU when no capable GPU is present, so CPU is the guaranteed backend on every machine.

GPU works out of the box without a separate CUDA Toolkit install:

- `Bishop.Flow.csproj` sets `<IncludeNativeLibrariesForSelfExtract>false</IncludeNativeLibrariesForSelfExtract>`,
  so single-file publish keeps the Whisper native libs (`ggml-cuda-whisper.dll` et al.) **beside
  the exe** rather than self-extracting them to a temp dir.
- On an NVIDIA machine (gated on `nvidia-smi`), `install.ps1` downloads, SHA256-verifies, and
  extracts the pinned CUDA 12.6 redist DLLs (`cudart64_12.dll`, `cublas64_12.dll`,
  `cublasLt64_12.dll`) into the same folder. CUDA loads only when the native libs sit alongside
  these redist DLLs.

On startup the app logs `Whisper inference backend: GPU (CUDA)` or `... CPU`. If it loads CPU on a
machine that has an NVIDIA GPU, it logs a warning naming the missing redist DLLs and pointing at
`install.ps1` — a silent CPU fallback on a GPU box almost always means those DLLs are absent.
