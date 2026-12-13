# Northstar ModBrowser

Browse, install, update and uninstall [Thunderstore](https://northstar.thunderstore.io) mods for Titanfall 2 from inside the game. The mod adds a "Browse Thunderstore" button to Northstar's Mods menu.

## Requirements

- Windows 10 or 11, 64-bit
- Titanfall 2 with [Northstar](https://northstar.tf)

## Installation

1. Download `Tojioo-ModBrowser-<version>.zip` from the [latest release](https://github.com/Tojioo/Northstar-ModBrowser/releases/latest).
2. Place the zip into `Titanfall2\R2Northstar\packages`, right-click it and choose "Extract All". Afterwards there should be the following structure:

   ```
   Titanfall2
   └── R2Northstar
       └── packages
           └── Tojioo-ModBrowser-<version>
               ├── mods
               └── plugins
   ```

   Then delete the zip.

3. Start the game. The Mods menu now has a "Browse Thunderstore" button.

To update ModBrowser, delete the old `Tojioo-ModBrowser-<version>` folder first. Northstar disables a mod when two of its versions are installed.

To build it yourself, see [DEVELOPMENT.md](DEVELOPMENT.md).

## Usage

1. Open Mods and press "Browse Thunderstore".
2. Search by mod or author name, pick a category, or change the sort order (downloads, last updated, name).
3. Select a mod to see its details. Installed mods get a green mark, mods with an available update a yellow one.
4. Press Install, Update or Uninstall. Install also installs the mod's dependencies, Uninstall leaves them installed.
5. Press "Reload Mods" to load the changes. Mods that come with a plugin (a DLL) only load after a game restart.

Uninstalled mods go to the Windows Recycle Bin. NSFW and deprecated mods are hidden unless you turn them on in Northstar's Mod Settings. Northstar itself and mod managers never show.

## Troubleshooting

| Message in the browser | What to do |
|---|---|
| "ModBrowserPlugin.dll not loaded. Reinstall Tojioo-ModBrowser, then restart the game." | Check that `R2Northstar\packages\Tojioo-ModBrowser-<version>\plugins\ModBrowserPlugin.dll` exists. Some antivirus programs remove unknown DLLs. Allow it there, then restart the game. |
| "ModBrowser plugin is not answering." or "No answer from the ModBrowser plugin after <n> s." | The browser retries every 5 seconds while it is open. If the message stays, restart the game. |
| "ModBrowser plugin <v> differs from the mod <v>. Restart the game." | The plugin only loads at game start, so after an update the old one still runs. Restart the game. |

If a problem stays, add `-modbrowser-debug` to `ns_startup_args.txt` in the Titanfall 2 folder, restart the game, and attach the newest `R2Northstar\logs\nslog*.txt` to an [issue](https://github.com/Tojioo/Northstar-ModBrowser/issues). ModBrowser's lines start with `[MODBROWSR]`.

## Contributing

Bugs and ideas go to [Issues](https://github.com/Tojioo/Northstar-ModBrowser/issues). Planned work is in [BACKLOG.md](BACKLOG.md). For code changes, see [DEVELOPMENT.md](DEVELOPMENT.md). Pull requests go to the `dev` branch.

## License

ModBrowser is licensed under [ANC-SA-2.0](LICENSE). In short: you can use, share and modify it for free, and earn money with content about it, such as streams or videos. Selling it, putting it behind a paywall, or hosting packages anywhere other than Thunderstore and this repo's release page is not allowed. Modified versions keep the same license and credit this repo.

The menu files based on Northstar's own mods stay under the MIT license. See THIRD-PARTY NOTICES in [LICENSE](LICENSE).