# TODO

## Step 2: the picker, the wrappers, the switch-over

Layout as Matthew described it (2026-12-22): search bar across the top, the folder list on
the left (bookmarks, recent folders, subfolders), the files of the highlighted folder on
the right.

- [ ] Decide with Matthew: should Enter on a file in the right-hand pane open it (as the
      Python version does), or does the pane only show files? And does it list the
      highlighted folder's subfolders too, or files only? (`FolderListing.List` has
      `includeFolders` for either.)
- [ ] Drawing helpers of our own, in one file (box, cursor moves, colours, key reading); no
      UI library. Console escape codes for output, ReadConsoleInput for keys.
- [ ] The picker: search box, folder list, files pane. Keys: up/down, Enter (go; Enter on
      ".." goes up), right/left to go into and out of folders (at the edges of the search
      text, as in the Python version), Ctrl+B bookmark, Ctrl+D delete bookmark / forget
      recent, Esc quit. Cursor starts on the first real row until you move away.
- [ ] Hand-off to the shell: the picker prints the chosen folder and the wrapper `cd`s
      there (as fzf does), so no `last_target` file and no `root which`.
      **Risk to check first:** a PowerShell wrapper reading a native program's stdout
      decodes it with `[Console]::OutputEncoding` (an OEM code page by default), so a
      non-ASCII folder name could arrive mangled. If that can't be made safe, go back to
      the Python version's way: a UTF-8 file the wrapper reads.
- [ ] `install-shell` / `uninstall-shell` for PowerShell (5.1 and 7, every console profile)
      and cmd (doskey AutoRun). Same markers as the Python version, so installing replaces
      its block in place. Wrappers call the exe by full path, so the Python `root.exe` in
      Program Files can't shadow it.
- [ ] Exit code 130 on Esc, as the Python version.
- [ ] Headless tests of the picker through ConPTY (see the notebook's GUI file).
- [ ] The console output path (`ConsoleText` writing with WriteConsoleW) hasn't been seen
      in a real console window yet; only the redirected path has been run. Check it then.
- [ ] Matthew tries it in Windows Terminal, then switches over. The Python version stays
      until `pip uninstall root-cli`.

## Later, maybe

- [ ] Folders with the Hidden or System attribute (`$Recycle.Bin`, `System Volume
      Information`) show at a drive root, as in the Python version, which only hides names
      starting with a dot. Hiding them too would be more Windows-like.
- [ ] `[...]` in a search_roots pattern is taken literally; Python treats it as a set of
      characters. Nobody uses it today.
- [ ] Theme / colours setting.

## Left out on purpose (2026-12-22)

bash/zsh/fish and macOS/Linux; dimming git-ignored folders; the preview delay setting;
Shift+Enter; `root which`, `last_target` and the no-wrapper warning; `init-shell`; cleanup
of hand-pasted copies of the old wrapper. Matthew can ask for any of them back.
