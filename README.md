# root (C#)

[![CI](https://github.com/MatthewCarven/Root-CSharp/actions/workflows/ci.yml/badge.svg)](https://github.com/MatthewCarven/Root-CSharp/actions/workflows/ci.yml)

`root` gets you to the folder you want without much typing. Type `root`, pick a folder
from your bookmarks, your recent folders or the folders around you, and your shell `cd`s
there.

This is the Windows-only C# version of the Python `root` (`..\Root\root`). It builds to a
single native `root.exe` that needs nothing else installed: commands take about 8 ms and
the picker is on screen in about 50 ms, where the Python version takes about 170 ms for a
command and half a second for its picker. It runs on Windows 10 (1607) and 11, in
PowerShell 5.1 and 7 and in cmd.

## The picker

```
┌─ root ───────────────────────────────────────────────────────────────┐
│ › type to search, or browse with the arrow keys                      │
└──────────────────────────────────────────────────────────────────────┘
┌─ C:\Users\me\code ─────────────────────────┐┌─ Projects ─────────────┐
│ .   this folder                            ││ ClaudeRoot\            │
│ ..  up a level                             ││ Root\                  │
│ * proj  C:\Users\me\code\Projects          ││ notes.txt              │
│ ~ C:\Users\me\Documents                    ││ README.md              │
│ > Projects\                                ││                        │
└────────────────────────────────────────────┘└────────────────────────┘
 Enter go  → into  ← up  Tab files  Ctrl+B bookmark  Ctrl+D remove  Esc quit
```

The left list has `*` bookmarks, `~` recent folders, `>` the folders inside the one you're
browsing, and while you search, `?` folders from your search roots. The right pane shows
what's in the highlighted folder.

| Key | Does |
|---|---|
| typing | fuzzy-search every source at once |
| Up / Down, PgUp / PgDn | move in the list |
| Enter | go to the highlighted folder (on `..`, go up a level instead) |
| Right | at the end of the search text: browse into the folder |
| Left | at the start of the search text: browse up a level |
| Tab | into the right-hand pane and back |
| Enter in the pane | open a file with its usual program (the picker stays open), or go to a folder |
| Right in the pane | browse into that folder |
| Ctrl+B | bookmark the highlighted folder (type a name, Enter; Esc to cancel) |
| Ctrl+D (or Ctrl+H) | remove a bookmark, or forget a recent folder |
| Ctrl+L | draw the whole screen again (it also does this when the window gets the focus back) |
| Esc or Ctrl+C | quit without going anywhere (exit code 130) |

With nothing typed, the highlight starts on the first real row, so Enter takes you
somewhere new; once you've browsed elsewhere it starts on `.`, so Enter goes to the folder
you're looking at.

The mouse works too:

| Mouse | Does |
|---|---|
| click a row | highlight it (in the folder list, the right pane then shows what's in it) |
| double-click a row | what Enter does there: go to the folder (on `..`, up a level), or open a file |
| click the search box | type there again, with the caret where you clicked |
| wheel | scroll the list under the pointer, 3 rows a notch; the highlight stays put, and the next key brings it back into view |

While the picker is open, the mouse belongs to it: to select text in Windows Terminal,
hold Shift as you drag. In a console window, quick edit is off until the picker closes.

### Colours

Pick a theme in `config.toml` (`root config` shows where it is):

```toml
theme = "light"
```

| Theme | For |
|---|---|
| `dark` | dark backgrounds; the default |
| `light` | light backgrounds: nothing in bright white, darker colours |
| `mono` | no colour at all: bold, reverse video and an underline, and heavy lines round the box that has focus |
| `high contrast` | bright colours only on a dark background, and heavy lines round the box that has focus |

With no theme in the file, root uses `dark`, or `mono` when the `NO_COLOR` environment
variable is set. A theme in the file wins over `NO_COLOR`.

To change single parts of the theme, add a `[colors]` table (or `[colours]`) at the end
of the file:

```toml
[colors]
folder = "bright blue"
border = "#5f87af"
selection = "#264f78"
```

A colour is one of the terminal's own 16, which follow its colour scheme (`black`, `red`,
`green`, `yellow`, `blue`, `magenta`, `cyan`, `white`, `grey`, and `bright red` and so on),
`default` for the terminal's own text colour, or an exact `#rrggbb`, which doesn't follow
the scheme. A part keeps its theme's bold when its colour changes.

| Part | Colours |
|---|---|
| `text` | folder names and paths, file names, the search text |
| `dim` | hints, the paths beside bookmarks, "this folder" and "up a level" |
| `border`, `active_border` | box lines, and the box that has focus |
| `title` | box titles |
| `prompt` | the `›` before the search text |
| `folder` | folders in the right-hand pane |
| `key` | key names on the bottom line |
| `note`, `error` | messages on the bottom line |
| `bookmark`, `recent`, `found`, `subfolder` | the `*`, `~`, `?` and `>` marks in the list |
| `selection` | the highlighted row's background, in place of reverse video |
| `selection_unfocused` | the folder list's highlighted row while the pane has focus |

A theme or colour root doesn't know stops it with a message naming the setting, as any
other setting of the wrong kind does. The Python version ignores both settings. The heavy
lines need a font that has them, such as Consolas or Cascadia; Lucida Console hasn't.

## Commands

```
root                         open the picker
root add NAME [PATH]         bookmark PATH (default: this folder) as NAME
root rm NAME                 remove a bookmark
root ls                      list bookmarks
root recent                  list folders by frecency
root forget [PATH]           drop PATH (default: this folder) from history
root config                  show where root keeps its files
root install-shell SHELL     set up `root` in powershell, cmd or all
root uninstall-shell SHELL   take that out again
root --version
```

## Setting it up

A program can't change its shell's folder, so `root` in the shell is a small wrapper: it
runs root.exe, which prints the folder you chose, and goes there.

1. Download `root.exe` from the
   [latest release](https://github.com/MatthewCarven/Root-CSharp/releases/latest), or build
   it (below). Put it where it will stay, in a folder you can write to.
2. Run it from there: `.\root.exe install-shell all` (or `powershell`, or `cmd`).
3. Open a new window.

To update, copy a newer `root.exe` over the old one. The wrappers don't change.

- **PowerShell**: a `root` function goes into the console profile (`$PROFILE`) of each
  edition installed, 5.1 and 7, between `# >>> root shell wrapper >>>` markers. They're
  the Python version's markers, so its block is replaced in place.
- **cmd**: `root.cmd` is written beside `root.exe`, and cmd's AutoRun
  (`HKCU\Software\Microsoft\Command Processor`) gets `doskey root="...\root.cmd" $*`.
  Anything else in AutoRun is kept.

The wrappers run root.exe by its full path, so the Python version's `root.exe` on PATH
doesn't get in the way. Moved root.exe? Run `install-shell` again from the new place.
`uninstall-shell` takes out what install put in, and any Python version's wrapper too.

root.exe prints the folder in UTF-8 and the wrappers read it as UTF-8 (PowerShell by
setting `[Console]::OutputEncoding` around the call, cmd with `chcp 65001`), so folder
names in any script arrive intact whatever the console's code page. The picker draws on
the console itself, not on stdout.

## Shared with the Python version

Both versions use the same files in `%LOCALAPPDATA%\root\` (or `$ROOT_CONFIG_DIR`), so
bookmarks, history and settings carry straight over, and either version can be used
while the other is installed:

- `config.toml`: `search_roots`, `max_results`, `recent_limit`, `show_hidden`. The Python
  version's `preview_delay_ms` and `gitignored` are left in the file and ignored, and it
  ignores this version's `theme` and `[colors]` in turn.
- `bookmarks.toml`: written in the same form the Python version writes it.
- `history.json`: same frecency formula. Files opened from the picker go in its
  `launches` section, as the Python version records them.

Folder paths are stored the way Python's `resolve()` gives them (links followed, each name
in its on-disk case), so both versions add to the same history entries.

## Building

Needs the .NET 10 SDK (pinned in `global.json`) and, for the native exe, Visual Studio's
C++ tools.

```powershell
dotnet test Root.slnx
```

```powershell
$env:PATH = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer;$env:PATH"
dotnet publish src\Root\Root.csproj -c Release -r win-x64 -o publish
```

The first line puts `vswhere.exe` on PATH; without it the native link step fails with
"'vswhere.exe' is not recognized".

The picker's tests run the real root.exe in a pseudo console (ConPTY), headless, with keys
and the mouse sent as a terminal sends them, and the wrapper tests run PowerShell 5.1,
PowerShell 7 and cmd through it with a folder named `café ✓`. They use the root.exe built with the tests; to run them against a published
native exe instead:

```powershell
$env:ROOT_TEST_EXE = "$PWD\publish\root.exe"; dotnet test Root.slnx --filter PickerConsoleTests
```

CI (`.github/workflows/ci.yml`) runs all three on GitHub's Windows runner for every push
and pull request. The publish treats warnings as errors there, so a trimming or AOT
warning fails the run. Each run keeps the root.exe it tested, as an artifact called
`root-exe`.

### Releasing

1. Set the new version in `Cli.Version` (`src/Root/Cli.cs`), then commit and push.
2. Tag that commit and push the tag:

   ```powershell
   git tag v0.2.0
   git push origin v0.2.0
   ```

CI runs as usual. If the tag doesn't match `root --version`, the run fails and nothing is
released. If everything passes, a release job makes a GitHub Release named after the
tag, with that run's root.exe and `SHA256SUMS.txt` attached. A tag with a hyphen, such as
`v0.3.0-rc1`, makes a pre-release.

## Layout

| File | What it does |
|---|---|
| `src/Root/Cli.cs` | The commands, and the picker's loop |
| `src/Root/Picker.cs` | The picker: keys and the mouse in, screen out, no console |
| `src/Root/Tui.cs` | Drawing and input helpers: canvas, boxes, colours, widths, keys, the mouse, the console |
| `src/Root/Theme.cs` | The picker's themes, and the colours `config.toml` can change |
| `src/Root/ShellInstall.cs` | The wrappers, `install-shell` and `uninstall-shell` |
| `src/Root/Candidates.cs` | The folder list: bookmarks, recents, subfolders, search roots |
| `src/Root/FolderListing.cs` | A folder's contents, for the right-hand pane |
| `src/Root/Matcher.cs` | Fuzzy matching, scored exactly as the Python version scores |
| `src/Root/History.cs` | Frecency history (`history.json`) |
| `src/Root/Config.cs` | Settings (`config.toml`) and bookmarks (`bookmarks.toml`) |
| `src/Root/MiniToml.cs` | The small part of TOML those two files use |
| `src/Root/PathUtil.cs` | Paths the way Python's pathlib handles them on Windows |
| `src/Root/ConsoleText.cs` | Output that keeps every character of a path |
| `tests/Root.Tests/ConPty.cs`, `VtScreen.cs` | A pseudo console to run root.exe in, and a small terminal to read its screen |

## License

MIT, like the Python version.
