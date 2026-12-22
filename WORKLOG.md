# Worklog

## 2026-12-22: why C#, and what to keep

Matthew wanted the Python `root` (`..\Root\root`) redone in C# or C++, for Windows 10 and
later only, simpler, and without a full terminal UI framework. Decided:

- **C# on .NET 10 with Native AOT.** One `root.exe`, nothing to install where it runs.
  C++ would also have reached Windows 10, but C# is far closer to the Python, so the port
  and its tests carry over more directly.
- **Why bother:** the Python version spends about 440 ms (766 ms cold) importing its
  Textual UI before drawing anything; Python itself starts in 65 ms.
- **Layout (Matthew's):** search bar on top, folder list on the left (with history), the
  highlighted folder's files on the right.
- **Kept:** fuzzy search over bookmarks, history, subfolders and search_roots; frecency;
  the same data files; up/down, Enter, right/left, Ctrl+B, Ctrl+D, Esc; add, rm, ls,
  recent, forget, config, install-shell, uninstall-shell; PowerShell 5.1 and 7, and cmd.
- **Dropped:** see the end of `TODO.md`.

## 2026-12-22: step 1, the core

Built the core and the commands; the picker is step 2.

- **Native build:** works from this folder despite the `=` in a parent folder's name (that
  trouble is only `link.exe`'s `/LIBPATH`). It does need `vswhere.exe` on PATH: without it
  ILCompiler's `findvcvarsall.bat` prints "'vswhere.exe' is not recognized" into the
  linker's command line and the link fails with exit 123. A trivial exe was 848 KB and
  started in 13 ms; root.exe with the core is 1.8 MB.
- **Paths:** history keys must match the Python version's, which come from pathlib's
  `resolve()` (GetFinalPathNameByHandle: links followed, on-disk case). `PathUtil.Resolve`
  does the same through P/Invoke, and every path dictionary ignores case.
- **TOML:** no package. `MiniToml` handles the part the two files use and refuses the rest
  with a line number. A Windows path in `"..."` with single backslashes gets a hint, since
  `"C:\Users"` is the likely mistake when hand-editing.
- **history.json:** read with JsonDocument (no reflection, so AOT-safe), lenient like the
  Python reader. Its `launches` section is written back unchanged. An unreadable file is
  copied to `history.json.bak` before the first save replaces it (Python just overwrote
  it). Saves are atomic (write a temp file, then move it over).
- **Output:** to a console, WriteConsoleW (UTF-16), as Python does; redirected, UTF-8 with
  no BOM. .NET's own Console.Out would use the console's code page.
- **Matcher:** ported unchanged; a test holds ten scores printed by the Python matcher.
  Noticed while doing that: its greedy left-to-right matching scores "root" against
  `...\Root\root` at -12.94, because the letters are taken from far apart. That's the Python
  behaviour, kept as is.

Tests: 152, all passing. Ported from the Python suite (matcher, history, config,
candidates, preview listing) plus TOML, paths and commands. Seven deliberate bugs (case in
path keys, sort order, bookmark key quoting, matcher streak, launches dropped, resolve
skipping the disk, recent rows not deduplicated) were each caught by at least one test.

Checked against Matthew's real files, read-only (`ls`, `recent`; file times unchanged
afterwards): his bookmark and all 37 history entries read correctly, and `root recent`
prints exactly what the Python version prints. It takes 21 ms against Python's 170 ms.
A folder named `café ✓` survived bookmarking and a redirected `ls` as UTF-8.
