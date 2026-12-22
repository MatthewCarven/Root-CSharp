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

## 2026-12-23: step 2, the picker and the wrappers

**Matthew's choices:** the right-hand pane lists folders and files, and Tab goes into it,
where Enter opens a file (the picker stays open) or goes to a folder, as in the Python
version.

**The hand-off, checked before building on it.** The picker prints the chosen folder to
stdout and the wrapper `cd`s there, so the picker draws on CONOUT$ and reads CONIN$
directly. Matthew's consoles start in code page 437 (OEMCP; the Claude tool's own shell
runs at 65001, which hides the problem). A stand-in exe drew on the console and printed
`...\café ✓` as UTF-8, run under ConPTY:

| Shell | Wrapper reading plainly | Wrapper switching to UTF-8 around the call |
|---|---|---|
| PowerShell 5.1 | mangled, Set-Location fails | arrives intact, 437 restored after |
| PowerShell 7.7 | mangled, fails | arrives intact, 437 restored |
| cmd | mangled, `cd` fails | arrives intact (`chcp 65001` around `for /f`), 437 restored |

So no `last_target` file. A UTF-8 file wouldn't have helped cmd anyway: cmd decodes files
in the console code page too. The PowerShell switch is zoxide's way:
`[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)` in a try/finally.

**The Python version's cmd install never worked.** Its AutoRun entry,
`(doskey root="..." $*) ::root-doskey::`, is a syntax error to cmd ("::root-doskey:: was
unexpected at this time"), so the macro is never defined. Matthew has no AutoRun, so
nothing is broken today. This version writes a plain `doskey root="..." $*` and recognises
both forms, so installing or uninstalling replaces the old one.

**Wrappers.** The PowerShell function is pure ASCII (5.1 reads a BOM-less profile in the
ANSI code page): a non-ASCII exe path is spelled `('C:\Zo' + [char]0x00EB + ...)`. It also
switches to UTF-8 for `root ls | ...`. root.cmd sits beside root.exe and finds it with
`%~dp0`, so the batch file is ASCII whatever the folder's name. Profiles are read by BOM
(UTF-16 LE/BE, UTF-8 with or without), refused if they aren't valid text in one of those
rather than spoiled, and written back in place (so a profile that's a link stays one) with
their own encoding and line ends. Install, then uninstall, gives back the profile exactly.
Profile paths come from the Documents folder (`SpecialFolder.MyDocuments`, which follows a
OneDrive move as `$PROFILE` does) instead of asking each edition; checked against what 5.1
and 7 report on this laptop. Both of Matthew's profiles hold the Python block at lines 1-42.

**Differences from the Python picker**, all small:
- Esc while naming a bookmark cancels the bookmark; Python's quit the whole picker.
- Right on a folder in the pane browses into it and returns to the list (Python stayed in
  the pane, now showing a different folder). Typing in the pane goes back to the search.
- Choosing a bookmark whose folder has gone says so, rather than printing it for the
  wrapper's `cd` to fail on.
- Folders show with `\` rather than `/`. Ctrl+Backspace and Ctrl+W delete a word.
- No preview delay: every key waiting is handled before the next draw, so a held arrow key
  lists only the folder it stops on.

**Drawing.** A canvas of cells (a wide character takes two), drawn row by row, rewriting
only rows that changed. The terminal's own 16 colours, so the scheme follows Windows
Terminal's. Autowrap off, so the last cell of the last row never scrolls. Ctrl+C is a key
(processed input off); Ctrl+Break still kills, so a handler puts the console back first.

**A bug the tests caught:** `Style` was a `record struct` with defaults in its primary
constructor. `new Style()` and `default(Style)` skip those defaults, so "plain" was colour
0 on 0: black on black for every cell nobody styled. Colours are now stored plus one, so the
all-zero value means the terminal's own.

**Tests: 256**, all passing (104 new). Unit tests for the drawing helpers, the picker's keys
(no console), and the install text handling against a fake Documents folder and AutoRun.
Nine ConPTY tests run the real root.exe headless: drawing, every key, resizing, Esc leaving
the screen as it was, and PowerShell 5.1, PowerShell 7 and cmd each going to `café ✓`
through the wrapper install-shell writes. The same nine pass against the published native
exe (`ROOT_TEST_EXE`). Ten deliberate faults (no UTF-8 switch in either wrapper, alternate
screen not left, Ctrl+C left as a signal, key-ups counted, wrong default highlight, Left not
going up, Esc while naming quitting, the Python AutoRun form unrecognised, lenient profile
decoding) were each caught.

**Size and speed** (native, this laptop): root.exe 2.9 MB (was 1.8; Process, Regex and the
registry). `--version` and `ls` 7-8 ms. The picker's first frame 35-55 ms after launch under
ConPTY, against about half a second for the Python one.

Not seen headless: opening a file from the pane in the native build, since it opens a
window. That's for Matthew's trial.
