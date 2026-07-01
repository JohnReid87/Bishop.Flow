# bishop.flow

> See [.bishop/BISHOP_CONTEXT.md](./.bishop/BISHOP_CONTEXT.md) — Bishop CLI reference and live workspace state for LLM agents.

<!-- Add a description of this workspace here: what it is, who uses it, and
     the conventions a contributor (human or LLM) needs to know. -->

## Install & autostart

`install.ps1` at the repo root is the one-command path from a fresh clone to a running,
auto-starting install. It publishes a self-contained, single-file exe to
`%LOCALAPPDATA%\Programs\Bishop.Flow\` (a per-user, non-world-writable location; override with
`-InstallDir`), creates a Startup-folder shortcut for autostart-on-login, and launches the app.
Re-running republishes cleanly over an existing install. `uninstall.ps1` reverses install.ps1's
side effects — resolving `InstallDir` the same way — by stopping the app, removing the install
folder and both shortcuts, and (with confirmation) deleting the `%APPDATA%\Bishop\Flow` and
`%LOCALAPPDATA%\Bishop\Flow` app data.

## GPU acceleration (CUDA)

The app ships both the CUDA and CPU Whisper runtimes. Whisper.net probes CUDA first and falls
back to CPU when no capable GPU is present, so CPU is the guaranteed backend on every machine.

GPU works out of the box without a separate CUDA Toolkit install:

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

On startup the app logs `Whisper inference backend: GPU (CUDA)` or `... CPU`. If it loads CPU on a
machine that has an NVIDIA GPU, it logs a warning naming the missing redist DLLs and pointing at
`install.ps1` — a silent CPU fallback on a GPU box almost always means those DLLs are absent.
