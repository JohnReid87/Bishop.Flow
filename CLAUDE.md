# Bishop Flow

Local push-to-talk dictation for Windows (.NET 10 WPF tray app; Parakeet via sherpa-onnx by
default, Whisper optional).

- **Read [CONTEXT.md](./CONTEXT.md) first.** It covers priorities, architecture, the build/test
  loop, conventions and gotchas. [README.md](./README.md) covers user-facing behaviour and every
  setting.
- **Before calling work done:** `dotnet build`, `dotnet test`, and
  `dotnet tool run slopwatch -- analyze` (0 issues). If a test fails, run the test exe directly for
  the details (see CONTEXT.md).
- **To try a change for real,** run `pwsh install.ps1`: the installed app is single-instance, so a
  `dotnet run` copy exits straight away.
- **Keep the docs true.** A change to a setting, tray item or user-visible behaviour updates
  README.md in the same change; a change to architecture or workflow updates CONTEXT.md.
- Work on `master`; the remote is `Bishop.Flow`. Commit or push only when asked. There's no task
  board, and "card N" in old commits refers to a retired tool.
