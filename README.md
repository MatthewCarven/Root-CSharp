# root (C#)

`root` gets you to the folder you want without much typing. Type `root`, pick a folder
from your bookmarks, your recent folders or the folders around you, and your shell `cd`s
there.

This is the Windows-only C# version of the Python `root` (`..\Root\root`). It builds to a
single native `root.exe` that needs nothing else installed and starts in about 20 ms; the
Python version takes about 170 ms for a plain command and about half a second to load its
picker. It runs on Windows 10 and 11.

## Status

Step 1 of 2 is done: the core and the commands. The picker itself, the shell wrappers
(PowerShell and cmd) and the install commands are step 2. Until then, `root` with no
command says the picker isn't built yet.

## Commands

```
root add NAME [PATH]   bookmark PATH (default: this folder) as NAME
root rm NAME           remove a bookmark
root ls                list bookmarks
root recent            list folders by frecency
root forget [PATH]     drop PATH (default: this folder) from history
root config            show where root keeps its files
root --version
```

## Shared with the Python version

Both versions use the same files in `%LOCALAPPDATA%\root\` (or `$ROOT_CONFIG_DIR`), so
bookmarks, history and settings carry straight over, and either version can be used
while the other is installed:

- `config.toml`: `search_roots`, `max_results`, `recent_limit`, `show_hidden`. The Python
  version's `preview_delay_ms` and `gitignored` are left in the file and ignored.
- `bookmarks.toml`: written in the same form the Python version writes it.
- `history.json`: same frecency formula. Its `launches` section (files the Python version
  opened) is kept as it is.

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

## Layout

| File | What it does |
|---|---|
| `src/Root/Cli.cs` | The commands |
| `src/Root/Candidates.cs` | The folder list: bookmarks, recents, subfolders, search roots |
| `src/Root/FolderListing.cs` | A folder's contents, for the right-hand pane |
| `src/Root/Matcher.cs` | Fuzzy matching, scored exactly as the Python version scores |
| `src/Root/History.cs` | Frecency history (`history.json`) |
| `src/Root/Config.cs` | Settings (`config.toml`) and bookmarks (`bookmarks.toml`) |
| `src/Root/MiniToml.cs` | The small part of TOML those two files use |
| `src/Root/PathUtil.cs` | Paths the way Python's pathlib handles them on Windows |
| `src/Root/ConsoleText.cs` | Output that keeps every character of a path |

## License

MIT, like the Python version.
