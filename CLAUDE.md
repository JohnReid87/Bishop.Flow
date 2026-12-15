# Wafl

Local push-to-talk dictation for Windows (.NET 10 WPF tray app; Parakeet via sherpa-onnx,
on the CPU or an NVIDIA GPU).

- **Read [CONTEXT.md](./CONTEXT.md) first.** It's the developer doc: priorities, stack,
  architecture, the build/test loop, conventions, gotchas and releasing. [README.md](./README.md)
  is for people using Wafl: installing, behaviour and every setting.
- **Before calling work done:** `dotnet build`, `dotnet test`, and
  `dotnet tool run slopwatch -- analyze` (0 issues). If a test fails, run the test exe directly for
  the details (see CONTEXT.md).
- **To try a change for real,** run `pwsh install.ps1`: the installed app is single-instance, so a
  `dotnet run` copy exits straight away.
- **Keep the docs true, in the same change.** A setting, tray item or user-visible behaviour
  updates README.md, written for users (labels as the UI shows them, no class names or internals).
  Architecture, workflow, build, release and internals go in CONTEXT.md. A change people using Wafl
  would notice also adds a line under `## Unreleased` in [CHANGELOG.md](./CHANGELOG.md), in the
  README's voice; bench, refactoring, test and docs-only changes don't. Its sections become the
  GitHub release notes.
- Work on `master`; the remote is `Wafl`. Commit or push only when asked. There's no task
  board, and "card N" in old commits refers to a retired tool.
