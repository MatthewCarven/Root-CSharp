# ClaudeRoot: notes for Claude

The working agreement is the root `CLAUDE.md` one folder up. This file is only what's
particular to this project.

- This is the C# port of `..\Root\root` (Python). Matthew uninstalled the Python version
  on 2026-12-23, but its source is still there and both use `%LOCALAPPDATA%\root\`.
  **Keep the file formats compatible** so he can go back: `README.md` says how.
- `origin` is github.com/MatthewCarven/Root-CSharp, which is **public**; the branch is `master`.
  Keep machine details (user folders, real paths) out of new files and test data. CI
  (`.github/workflows/ci.yml`) runs the whole suite on GitHub's Windows runner. It then
  publishes the native exe and runs the ConPTY tests against that too.
- **Tests never touch the real config folder.** Every test gets its files from `TempDir`
  (`tests/Root.Tests/TempDir.cs`). Only `Program.cs` calls `RootPaths.FromEnvironment()`.
  The Python suite once overwrote Matthew's real `history.json` for three weeks.
- Reading the real files with `root ls` / `root recent` is safe and a good compatibility
  check. Anything that writes needs `$env:ROOT_CONFIG_DIR` pointed at the scratchpad.
- The native publish needs `vswhere.exe` on PATH (see `README.md`). Publish to the scratchpad
  (`-o`), not into the tree, while trying things.
- `global.json` pins SDK 10.0.404, whose NativeAOT packages are already in the NuGet cache.
- The picker is tested headless: `PickerConsoleTests` runs root.exe in a ConPTY
  (`ConPty.cs`, `VtScreen.cs`), and runs PowerShell 5.1, 7 and cmd through the wrappers.
  Nothing opens on screen. Don't test opening a file from the pane that way: it really
  opens one. `$env:ROOT_TEST_EXE` points those tests at a published native exe.
- Matthew's shells run `%LOCALAPPDATA%\Programs\root\root.exe` (since 2026-12-23), so
  publishing to `publish\` doesn't touch what he uses. Updating him is copying a new build
  over that exe, which he does himself. The wrappers needn't change.
- `install-shell` writes Matthew's real profiles and HKCU AutoRun. Tests give `CliContext`
  a `FakeShellPlaces`. From this app, HKCU writes may land in the app's private copy of
  the registry, so the real install is Matthew's to run in his own terminal.
- Plan and progress: `TODO.md` and `WORKLOG.md`.
