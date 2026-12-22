# ClaudeRoot: notes for Claude

The working agreement is the root `CLAUDE.md` one folder up. This file is only what's
particular to this project.

- This is the C# port of `..\Root\root` (Python). The Python version is still installed and
  in use; both share `%LOCALAPPDATA%\root\`. **Keep the file formats compatible** with it:
  `README.md` says how.
- **Tests never touch the real config folder.** Every test gets its files from `TempDir`
  (`tests/Root.Tests/TempDir.cs`). Only `Program.cs` calls `RootPaths.FromEnvironment()`.
  The Python suite once overwrote Matthew's real `history.json` for three weeks.
- Reading the real files with `root ls` / `root recent` is safe and a good compatibility
  check. Anything that writes needs `$env:ROOT_CONFIG_DIR` pointed at the scratchpad.
- The native publish needs `vswhere.exe` on PATH (see `README.md`). Publish to the scratchpad
  (`-o`), not into the tree, while trying things.
- `global.json` pins SDK 10.0.404, whose NativeAOT packages are already in the NuGet cache.
- Plan and progress: `TODO.md` and `WORKLOG.md`.
