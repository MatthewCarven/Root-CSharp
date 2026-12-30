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

## 2026-12-23: Matthew's first try, and the picker scrolling up

Matthew tried the picker in the Claude app's Terminal panel: it draws and works, and files
open from the pane. But each file he opened (PLAN.md, then README.md) scrolled the whole
picker up a line. The search box went off the top, and the rows the diff didn't rewrite
showed up twice.

**Why.** .md files open with VS Code here (`Code.exe "%1"`; there's no UserChoice). Code.exe
starts as root.exe's child, and Electron programs attach to their parent's console
(`AttachConsole(ATTACH_PARENT_PROCESS)`) unless `ELECTRON_NO_ATTACH_CONSOLE` is set, then
write on it. With focus in the pane the text cursor is hidden and sat where the last row
drawn ended, on the bottom row, so a line written there scrolled the screen. `Present`
only rewrites rows it thinks changed, so the scroll never got repaired.

**Reproduced headless**, without VS Code: a cmd started with `start /b` in the same pseudo
console writes `junk` and a line break on cue, as an attached program would. Before the
fix the screen came out exactly like Matthew's screenshot.

**The fix:**
- The hidden cursor waits at the top left, where a line break moves it down a row
  without scrolling anything.
- `ELECTRON_NO_ATTACH_CONSOLE=1` is set in root.exe's environment before opening a file,
  so VS Code doesn't write at all. VS Code's own `code` command does the same when it
  starts Code.exe.
- Redrawing rewrites every row in place (no clear, so no flicker). It happens on Ctrl+L,
  and whenever the console reports the window getting the focus back, so coming back from
  the program you opened repairs anything written meanwhile. This Windows' own ConPTY
  (conhost 10.0.22621) doesn't ask the terminal for focus reports (`ESC[?1004h`). So the
  test injects a real FOCUS_EVENT with `WriteConsoleInput` from PowerShell instead of
  sending `ESC[I`. Windows Terminal's newer ConPTY and plain console windows do deliver
  focus events. That's not checked here.

Each part was taken out in turn, and a test failed each time (5 of 5). Tests: 258.

**Found on the way:** a cmd running in the background of the same console puts the
console's input mode back to its own (processed input on) as it runs things. After that,
Ctrl+C kills root.exe (0xC000013A) instead of arriving as a key. Setting the mode again
before each read doesn't help, because cmd does it while root is waiting. A shell waiting
for root doesn't do this, so it's left alone; the test quits with Esc.

Matthew tried it again with the fix, opening files from the pane: "Looking good to me".
That finishes step 2. The switch-over (`install-shell all` from a permanent copy of
root.exe) is his to run.

## 2026-12-23: switched over

Matthew backed up both profiles (`.bak` beside each), copied root.exe to
`%LOCALAPPDATA%\Programs\root` and ran `install-shell all` from there, in the Claude app's
Terminal panel. Checked afterwards, read-only: in both profiles the Python block was
replaced in place by the new one and everything outside the markers is as before (ASCII,
CRLF, no BOM). root.cmd is beside root.exe and AutoRun holds the doskey line. `root`
works in new PowerShell 7, Windows PowerShell and cmd tabs. The Python version is still
installed, unused by the shells, sharing the same files.

## 2026-12-23: the Python version uninstalled

Matthew ran `pip uninstall root-cli`, which took `Python314\Scripts\root.exe` and the
editable-install files away (the source in `..\Root\root` stays). Checked afterwards,
read-only: `%USERPROFILE%\.root\bin` no longer exists, `.root` is empty, and there's no
`root` left on PATH (`where root` finds nothing; the wrappers call root.exe by its full
path). One leftover: the Python install-shell had put `%USERPROFILE%\.root\bin` on the
user PATH, and it's still there. It's harmless now the folder's gone. Removing it, and the
empty `.root`, is left to Matthew; the user PATH is a REG_EXPAND_SZ with a
`%USERPROFILE%` entry in it, so it's best edited in the Environment Variables dialog
rather than round-tripped through .NET, which expands it.

## 2026-12-23: on GitHub, with CI

Matthew made github.com/MatthewCarven/Root-CPP (public, empty) and gave me its URL. It's
`origin` now, with `master` pushed. I checked the history for secrets before pushing (none)
but only looked for machine details afterwards, the wrong way round. What's public that his
`root` repo didn't already show: his Windows user name and Desktop folder names, in
MatcherTests/MiniTomlTests test data and two doc lines. The commit
email was already public there. Leaving it or scrubbing it is Matthew's call.

CI (`.github/workflows/ci.yml`) runs on `windows-latest` (windows-2025-vs2026) for every
push and pull request. It installs the SDK from `global.json` and runs `dotnet test` in
Release. Then it does the native publish with `-warnaserror` and runs the ConPTY tests
against that exe. It takes about 1.5 minutes. All three steps were tried locally first.

The first run failed one test. `Ctrl_keys_reach_the_picker_as_keys` waited for "as alph"
at the end of the bookmark message. The runner's temp folder
(`C:\Users\runneradmin\...`) is six characters longer than here, which pushed that text
past the 90-column status line, where it's cut off. Reproduced locally with a longer
`TMP`. The test now waits for the message's start. It already checked the bookmark row
and the file. The second run passed: 258 tests, no publish warnings, 10 console tests
against the native exe.

Known limit, left alone: with a temp folder over about 55 characters (the runner's is
40), two more console tests fail, because the chosen path printed after the picker exits
wraps at 90 columns.

## 2026-12-23: scrubbed

Matthew asked for those details to come out. The test data now uses `C:\Users\me\...`,
`-=Projects=-` (which keeps the `=` and `-` that the TOML key tests need) and
`Chess Board` (which keeps the C/B initials). The matcher parity scores were recomputed
with the Python version's `matcher.score`, which still gives the old numbers for the old
paths. The TODO and the worklog now say `%USERPROFILE%`. The script that does it is in
the scratchpad (`sanitize.py`, idempotent). The same script, run over every commit with
`git filter-branch --tree-filter`, makes the history clean too. Force-pushing that is
Matthew's.

He force-pushed it (`bf30b3a`, same files as before, new SHAs from the first commit on).
Nothing in the history GitHub serves now holds the details. GitHub still answers for the
old commits by their full SHA. The four CI runs that pointed at them were deleted
(Matthew's yes), so nothing on GitHub links to them now.

## 2026-12-23: renamed to Root-CSharp

At Matthew's request the GitHub repo is now `Root-CSharp`, and its description says "The C#
Edition" (it said C++). GitHub redirects the old `Root-CPP` URLs, but `origin`, the README's
CI badge and `CLAUDE.md` now use the new name directly. The redirects stop working if a new
repo called `Root-CPP` is ever made under his account.

## 2026-12-27: a release job

Matthew asked for one. `ci.yml` now does three more things:

- Every run uploads the `root.exe` it tested as an artifact called `root-exe`.
- On a tag, a step checks that the tag is `v` plus what `root --version` prints
  (`Cli.Version`). If not, the run fails before anything is released. The version lives
  only in `Cli.cs`, so this is how the two are kept in step.
- A `release` job runs on `v*` tags after `test` passes, on ubuntu with `contents: write`.
  It downloads the artifact and runs `gh release create` with `root.exe`,
  `SHA256SUMS.txt`, a short note on installing and updating, `--generate-notes` and
  `--verify-tag`. A tag with a hyphen gets `--prerelease`.

The shape matches CEdit Tui's `ci.yml`, whose release job has made real releases with the
same action versions (checkout v7, upload-artifact v7, download-artifact v8, all still the
latest majors). Both scripts were run locally first. The release script ran with a
stand-in `gh` for `v0.2.0` and `v0.3.0-rc1`, and the arguments came out right. The tag
check passed `v0.2.0` and failed `v0.3.0` and `v0.2.0-rc1` with the error message. One
slip on the way: the first local run's stand-in wasn't on PATH (a `C:/` path in bash's
PATH), so the real `gh` ran. It stopped with "not a git repository" before any API call,
and `gh release list` is still empty. A tag push is the only real test of the job itself.
No tag has been pushed: the first release is Matthew's call.

## 2026-12-27: v0.2.0 released

Matthew said yes. `v0.2.0` was tagged on `8437676` and pushed. Run 52062581237 passed:
the tests, the tag check ("root 0.2.0" matched), and then the release job. The release
(github.com/MatthewCarven/Root-CSharp/releases/tag/v0.2.0) is a full release, not a
draft or a pre-release. It has `root.exe` (2,918,400 bytes) and `SHA256SUMS.txt`, and
the checksum in that file is the same as the digest GitHub shows for `root.exe`. The
notes are the install and update text with GitHub's "Full Changelog" link after it, so
`--notes` together with `--generate-notes` works as expected. The release job's first
real run went through first time.

Mouse support has its own session, which shares this checkout.

## 2026-12-27: the mouse

**What Matthew chose** (asked before building; the Python version's Textual lists went or
opened on one click and scrolled the view with the wheel):
- A click highlights a row, in either list. In the folder list the right pane then shows
  that folder. A double-click does what Enter does there: go to the folder (on `..`, up a
  level), or open a file (the picker stays open).
- The wheel scrolls the list under the pointer, 3 rows a notch, and leaves the highlight
  where it is. The next key brings the highlight back into view, as Textual did.
- A click in the search box puts typing back there, with the caret where it landed.
- While a bookmark is being named, the mouse does nothing.

**ConPTY, checked first with a probe** (a small program logging raw input records, run in
a pseudo console by the tests' `ConPty.cs`):
- This Windows' own ConPTY turns SGR mouse reports sent as input into real MOUSE_EVENT
  records: 0-based cells, the wheel as ±128 in the high word (a console window gives
  ±120, so only the sign is used), and a quick second press marked DOUBLE_CLICK by conhost
  itself. So the mouse can be tested headless for real, unlike focus reports.
- ConPTY asks the terminal for mouse reports (`ESC[?1003;1006h`) only when the program
  sets ENABLE_MOUSE_INPUT with ENABLE_EXTENDED_FLAGS and quick edit clear. With quick edit
  left on, or without the extended flags, it doesn't, and Windows Terminal would keep the
  mouse for selecting text.
- PowerShell 7 (with PSReadLine), Windows PowerShell and cmd all hand root input mode
  0x1F7, which includes the extended flags and quick edit, and setting it back afterwards
  turns quick edit back on. A mode read without the extended flags doesn't say whether
  quick edit was on, so root leaves quick edit alone then (and the mouse may not work):
  turning it off for good would break selecting text in that console window.

**The code:**
- `Tui.cs`: `MouseDecoder` turns records into clicks, double-clicks and wheel turns
  (moves, releases, drags and the other buttons are dropped). `Terminal.ReadInput`
  replaces `ReadKeys` and returns keys and mouse events in order. It keeps waiting while
  only unused input arrives, since ConPTY's any-event mode reports every move.
  Positions are made relative to the window.
- `Picker.cs`: `Handle(MouseInput)` beside `Handle(KeyPress)`. `Render` records where the
  search box and both lists are, and a click is matched against the last frame drawn. A
  double-click acts only on the row its first click highlighted. Two flags let a
  wheel-scrolled view stay put until the next key; without the mouse they never change.
- `Cli.cs`: the loop passes mouse events on, and the help text mentions the mouse.

**Tests:** unit tests for the decoder, the input mode and every mouse rule in `Picker`; a
ConPTY test that sends the wheel, a click and a double-click to the real root.exe and
checks the mouse request; and the PowerShell wrapper tests now check that the console's
input mode, quick edit included, is the same after root as before. 18 faults were put
into a scratch copy one at a time, and a test caught each one. The one missed at first
(a click in the folder list leaving the focus in the pane) got its own test. Tests: 282.
The native exe passes the 11 ConPTY tests too and is published to `publish\`.

Not yet seen on a real screen: Windows Terminal, the Claude app's Terminal panel, or a
plain console window. Matthew tries it with `. .\publish\try-root.ps1`.

**2026-12-30:** Matthew tried the published build: "All good i believe". He didn't say
which terminals he used. His installed root is still the old one until he copies
`publish\root.exe` over it.

## 2026-12-30: colour themes

Matthew chose named themes with single parts changed in config.toml, all four built-in
themes (dark, light, mono, high contrast), and colours as the terminal's 16 names or an
exact `#rrggbb`.

**How it works:**
- `theme = "light"` (case, spaces, hyphens and underscores don't matter) picks a built-in
  theme. `dark` is the look root had before.
- `[colors]` (or `[colours]`) changes one part at a time. There are 16 parts, from `text`
  to `selection_unfocused`; README "Colours" lists them. A part keeps its theme's bold when
  its colour changes. The two selection parts become a background colour in place of
  reverse video or the underline, and can't be `default`, which would hide the
  highlighted row.
- With no theme in the file, `NO_COLOR` (no-color.org) gives `mono`. A theme in the file
  wins over it, as that page asks.
- `mono` and `high contrast` draw heavy lines (┏━┓) round the box that has focus, since
  mono has no colour to show it. Consolas and Cascadia have those characters; Lucida
  Console doesn't (checked with GlyphTypeface).
- An unknown theme, part or colour stops root with a message naming the file and the
  setting, the same as a setting of the wrong kind. The Python version reads config.toml
  with `data.get`, so it ignores both new settings, and the two versions can still share
  the file. The default config.toml written on first run has both settings, commented out.

**The code:**
- `Theme.cs`: the four themes, `ParseColour`, `For` (theme, colours and `NO_COLOR`), `With`
  (one part changed) and `Highlight` (a style on a highlighted row).
- `Tui.cs`: `Style` holds exact colours (`Style.Rgb`, written as `38;2;r;g;b`) and an
  underline; `Box` can draw heavy lines.
- `Config.cs`: reads `theme` and `[colors]`, and checks them as it reads.
- `Picker.cs`: draws from its `Theme` (dark when it's given none). `Cli.cs` builds the
  theme from config.toml and `NO_COLOR`.

**Tests:** 351, all passing. New ones cover:
- every colour name, exact colours, and strings that aren't colours;
- the theme names, the part names, and that each part changes its own piece;
- every config error;
- each theme's colours on the drawn screen, and heavy lines following the focus;
- that the default config's commented example works once uncommented;
- a ConPTY run of root.exe with a theme and an exact colour, then with `NO_COLOR`, then
  with neither;
- a ConPTY run with an unknown theme, which exits 1 with the message.

The ConPTY tests now take `NO_COLOR` out of root's environment, so a runner that sets it
can't change their colours. The native exe passes all 13 ConPTY tests. It's published to
`publish\`, and it reads Matthew's real config.toml, which names no theme.
