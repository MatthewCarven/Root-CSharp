# TODO

## Step 2: the picker, the wrappers, the switch-over

Layout as Matthew described it (2026-12-22): search bar across the top, the folder list on
the left (bookmarks, recent folders, subfolders), the highlighted folder's contents on the
right.

- [x] Decided with Matthew (2026-12-23): the right-hand pane lists folders and files, and
      Tab goes into it, where Enter opens a file (the picker stays open) or goes to a
      folder, as in the Python version.
- [x] Drawing helpers of our own, in one file (`Tui.cs`): canvas, boxes, colours, widths,
      ReadConsoleInputW for keys, CONOUT$ for drawing.
- [x] The picker (`Picker.cs`), with the Python version's keys and default-highlight rules.
- [x] Hand-off to the shell through stdout, checked first (see the worklog): the wrappers
      read root.exe's UTF-8 output as UTF-8. No `last_target` file, no `root which`.
- [x] `install-shell` / `uninstall-shell` for PowerShell 5.1 and 7 and cmd, replacing the
      Python version's blocks.
- [x] Exit code 130 on Esc.
- [x] Headless tests of the picker and of all three shells' wrappers through ConPTY.
- [x] The console output path (`ConsoleText` with WriteConsoleW) is exercised by the ConPTY
      tests: root run bare prints the chosen folder there.
- [x] Matthew's first try (2026-12-23, in the Claude app's Terminal panel): it works, and
      opening files from the pane works, but each file opened (in VS Code) scrolled the
      picker up a line. Fixed the same day; see WORKLOG.
- [x] Matthew tried it again after the fix, opening files from the pane (2026-12-23):
      "Looking good".
- [x] Switched over (2026-12-23, Matthew ran it): root.exe copied to
      `%LOCALAPPDATA%\Programs\root`, `install-shell all` from there. Both profiles' Python
      block replaced in place (rest unchanged, `.bak` copies beside them), cmd AutoRun set.
      `root` works in new PowerShell 7, Windows PowerShell and cmd tabs.
- [x] Matthew ran `pip uninstall root-cli` (2026-12-23). `%USERPROFILE%\.root\bin` is gone
      and `.root` is empty.
- [x] Matthew took the dead `%USERPROFILE%\.root\bin` entry off his user PATH (the Python
      install-shell put it there; this port doesn't touch PATH) and deleted the empty
      `.root` folder (2026-12-23). Checked: no `.root` entry left, the PATH is still
      REG_EXPAND_SZ with its `%USERPROFILE%` entry intact, and the folder is gone.

## Releases

- [x] A release job in CI (2026-12-27): pushing a tag `vX.Y.Z` that matches `Cli.Version`
      makes a GitHub Release with the tested root.exe and `SHA256SUMS.txt`. README,
      "Releasing", says how.
- [x] The first release, `v0.2.0` (2026-12-27, Matthew's yes): made by the release job,
      with `root.exe` and `SHA256SUMS.txt`.
- [ ] The README says MIT, but there's no `LICENSE` file, so releases ship without one.
      Matthew's to add.

## Next (Matthew, 2026-12-27)

- [x] Mouse (2026-12-27), as Matthew chose it: a click highlights a row in either list, a
      double-click does what Enter does there, the wheel scrolls the list under the pointer
      (3 rows a notch) and leaves the highlight, and a click in the search box puts typing
      back there with the caret at the click. Tested headless through ConPTY. See WORKLOG.
- [x] Matthew tried the mouse with `publish\root.exe` (2026-12-30): "All good i believe".
      He didn't say in which terminals.
- [ ] Matthew copies `publish\root.exe` over `%LOCALAPPDATA%\Programs\root\root.exe` when
      he wants the mouse in his everyday shells. The wrappers don't change.
- [x] Theme / colours setting (2026-12-30), as Matthew chose it: `theme = "dark"`,
      `"light"`, `"mono"` or `"high contrast"` in config.toml, and a `[colors]` table for
      single parts, in the terminal's 16 colour names or `#rrggbb`. `NO_COLOR` gives mono
      when the file names no theme. See README "Colours" and WORKLOG.
- [ ] Matthew tries the themes with `publish\root.exe`. Not yet seen on a real screen:
      `light` on a light background, and the heavy lines of `mono` and `high contrast`.

## Later, maybe

- [ ] Folders with the Hidden or System attribute (`$Recycle.Bin`, `System Volume
      Information`) show at a drive root, as in the Python version, which only hides names
      starting with a dot. Hiding them too would be more Windows-like.
- [ ] `[...]` in a search_roots pattern is taken literally; Python treats it as a set of
      characters. Nobody uses it today.
- [ ] Show which letters of a row matched the search.

## Left out on purpose (2026-12-22)

bash/zsh/fish and macOS/Linux; dimming git-ignored folders; the preview delay setting
(the picker draws once per batch of keys instead, so a held arrow key doesn't stutter);
Shift+Enter; `root which`, `last_target` and the no-wrapper warning; `init-shell`; cleanup
of hand-pasted copies of the old wrapper. Matthew can ask for any of them back.
