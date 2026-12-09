# Plugin receiver design

Date: 2026-12-09. Status: approved, reviewed, not implemented.

## Goal

The receiver runs inside the game as a Native AOT Northstar plugin. Players need no .NET and no extra process. The browser UI keeps working as it does today.

## Scope

In:
- Shared receiver core used by the plugin and by a dev-only test host.
- Repo layout that mirrors the later Thunderstore package.
- Error handling for code that runs inside the game process.
- Plugin state in the UI, version check, debug mode.
- Tests against the shared core, in-game checklist for plugin-only code, dev deploy script.

Out (release spec, later):
- Thunderstore package: `manifest.json`, `icon.png`, `README.md`, zip build with `mods/`, the DLL and `LICENSE`.
- Guarding ModBrowser against uninstalling itself.
- Thunderstore rules for packages with DLLs, DLL size, whether the PDB ships.
- Installs that need more than the deadline: idle timeout or progress answers.
- Apply hint for packages that ship plugins: Northstar loads plugins only at start, so their answer should say "Restart the game to apply." instead of "Reload mods to apply."
- Release tests in game: plugin missing, loaded plugin DLL, next start, non-default profile.

## Decisions

| Topic | Decision | Reason |
|---|---|---|
| Receiver | Native AOT DLL loaded by Northstar (option B1) | No exe, no .NET for players, PoC passed every in-game test |
| Channel | Files in `save_data`, unchanged | UI side stays as is, proven in game |
| Repo layout | Mirrors the package (`mods/`, `plugin/`) | The release zips `mods/`, the built DLL and `LICENSE` |
| Code sharing | `#:include` (SDK 10.0.405) | Explicit per file, `dotnet run` rebuilds when an included file changes. `Directory.Build.props` worked too but needed `--no-cache` |
| Tests | Dev-only test host plus the PowerShell checks | Tests the same core and the same file channel the game uses |
| Debug switch | Launch argument `-modbrowser-debug` | Simple, fixed per session, players can add it for bug reports |
| Unload | Refused | `FreeLibrary` on a Native AOT DLL pulls the code out from under the runtime's threads |
| Plugin detection in UI | `PluginDependencies` in `mod.json` | Northstar defines a Squirrel constant that is 1 only while the DLL is loaded |
| Install deadline | 110 s per request in total | The UI waits 120 s, so an answer always arrives first. Packages that need longer can't be installed yet (about 140 MB at 10 Mbit/s) |
| Folders that can't be removed | Pending list, removed at the next start | `Init` runs before Northstar loads mods, so nothing holds the files then |
| Log through Northstar from the log thread | Accepted risk, thread starts writing after `Finalize` | `NSSys001` walks Northstar's plugin list without a lock. During startup that list still grows, so the thread waits for `Finalize`, which Northstar calls once every plugin is loaded. Afterwards only the `load_plugins`, `unload_plugins` and `reload_plugins` console commands can race it. Lines stay in `nslog`, which players send with bug reports |

## Layout

```
mods/Tojioo.ModBrowser/     mod.json, mod/   (content unchanged, dev junction points here)
plugin/
  ModBrowserPlugin.cs       entry file: Northstar interop, log queue, native stubs, Recycle Bin
  ReceiverHost.cs           entry file: dev test host, not shipped
  Core/
    Receiver.cs             startup, loop, claim, response, version constant
    Packages.cs             catalog, download, staging, install, update, uninstall, pending removals
    Json.cs                 records and source-generated JSON context
tests/                      Test-Receiver.ps1, Cases/
tools/Deploy-Plugin.ps1     build and copy the DLL into the game
docs/, LICENSE
```

Removed: `receiver/Receiver.cs`. Its logic moves into `plugin/Core/`. The NorthstarLauncher.exe check, polling of the old `saves` folder and the VisualBasic Recycle Bin call go away. Steam detection moves into `tools/Deploy-Plugin.ps1`.

Both entry files start with `#!/usr/bin/env dotnet`, because the SDK warns (CA2266) when an entry file with `#:include` lacks it. Both pull in `Core/*.cs` with `#:include`.

## Core contract

The core is an instance class. Its host passes:

| Input | Plugin | Test host |
|---|---|---|
| Profile folder | Folder above the DLL's `plugins` folder: `<profile>\plugins\` or `<profile>\packages\<package>\plugins\`, exactly where Northstar loaded it from | First argument |
| Log target `(level, message)` | Log queue | Console |
| Debug flag | `-modbrowser-debug` in Northstar's hooked `GetCommandLineA`, which includes `ns_startup_args.txt` | `--debug` |
| Delete strategy `(path)` | Recycle Bin through `SHFileOperationW` | `Directory.Delete(path, recursive: true)` |

The core derives `packages`, `save_data\Tojioo.ModBrowser` and its work paths from the profile folder: `<profile>\Tojioo.ModBrowser.lock`, `.staging`, `.trash` and `.pending`. It never touches the console.

`public const string Version = "0.3.0";` in `plugin/Core/Receiver.cs` is the plugin's version. Both hosts get it through `#:include`. It is not read from assembly attributes.

Kept from today, unchanged: request types (`status`, `install`, `update`, `uninstall`, unknown is rejected), validation order and messages, the blocked list (`northstar-Northstar`, `northstar-NorthstarReleaseCandidate`, `ebkr-r2modman`), depth-first dependency resolution with missing dependencies failing before any download, case-sensitive name comparison, response fields `id`, `status`, `message`, `installed[]`, and the info log line `<id> <status>: <message>` per request. New field: `version` in every response, the constant above.

## Startup

1. Open `<profile>\Tojioo.ModBrowser.lock` with `FileMode.OpenOrCreate`, `FileAccess.ReadWrite`, `FileShare.Read` and keep it open. An `IOException` other than `DirectoryNotFoundException` means another instance holds it. A missing profile folder is no lock conflict and fails the start. That instance logs `ModBrowser receiver: profile already in use`, touches no file and stops.
2. Clean start, best effort: permanently delete `request.json`, `request.processing`, `response.json`, the temp response, `.staging` and `.trash`. Each item has its own try, missing folders are skipped, failures are logged.
3. Pending removals: each folder in `.pending` goes through the delete strategy. Removed ones leave the list. A folder whose removal fails leaves the list too and counts as installed again, with the warning `Could not remove <folder> at start, it stays installed: <message>`.
4. Log `ModBrowser receiver <version> ready, profile <path>`, with ` (debug)` appended when debug is on.
5. Start the loop.

In game, steps 1 to 4 run in `Init` on a worker thread that `Init` starts and joins at once, because the Windows shell (the Recycle Bin call) must not run on the game's main thread before the game has set up COM. Northstar calls `Init` before it creates the UI VM and before it loads mods. The thread catches every exception and hands it back to `Init`, whose catch logs it. On a dedicated server (`-dedicated` on the hooked command line) `Init` only starts the log queue, logs `ModBrowser receiver not started on a dedicated server` and returns. The plugin reports context client and dedicated, so Northstar never unloads it with `FreeLibrary` after the Native AOT runtime has started.

## Data flow

1. The UI writes `request.json` (unchanged).
2. Each 500 ms tick first retries a pending temp response (see error handling 4). While one is pending, no new request is claimed.
3. Otherwise the core renames `request.json` to `request.processing`. A failed rename waits for the next tick.
4. The core handles the request.
5. The core writes `response.json` through a temp file and a replace.
6. Only then it deletes `request.processing`.

## Error handling

1. Every claimed request gets an answer. Each package step in an install catches every exception, `OperationCanceledException` included, and returns it as that package's error, so the dependency loop still builds `<package>: <error> Installed before the failure: <list>.` A catch-all per request is the backstop and answers `failed` with the message. The installed list comes from a helper that returns an empty list on failure.
2. Install and update get one deadline of 110 s per request. One `CancellationTokenSource` per request feeds the catalog fetch, every download and the extraction (`ZipFile.ExtractToDirectoryAsync`), and is checked before each move into `packages`. `HttpClient.Timeout` is infinite, so the deadline is the only limit. Running out answers `failed`, with "<package>: Timed out." inside the dependency message, or "Timed out loading the package list." when the catalog fetch ran out.
3. Installs are all-or-nothing per package.
   - As the last validation step, before any download, every target folder in the install order is checked with `Directory.Exists`. An existing one rejects the request with "<folder> already exists in packages." This also covers names that differ only in case on NTFS.
   - The download streams (`ResponseHeadersRead`) into `<profile>\Tojioo.ModBrowser.staging\<guid>.zip` and is extracted into `<guid>\`, which must contain `manifest.json` and `mods`.
   - `Directory.Move` puts it into `packages`, retried up to 20 times, 100 ms apart, on `IOException` and `UnauthorizedAccessException`, because Defender or the indexer may hold fresh files open.
   - On success and on failure the core deletes `<guid>.zip` and `<guid>\`.
   - Dependencies already moved into `packages` stay and are named in the message, as today.
4. Replacing `response.json` retries up to 20 times, 50 ms apart, on `IOException` and `UnauthorizedAccessException`, because `NSLoadFile` holds the file without share-delete while the UI polls. If all attempts fail, the temp file stays pending. The next tick retries it first and deletes `request.processing` once it succeeds.
5. Update and uninstall try every old folder and report all that failed. Per folder:
   - Call the delete strategy.
   - If that fails, move every `*.dll` below the folder's `plugins` to `<profile>\Tojioo.ModBrowser.trash\<guid>.dll.old` (Windows allows renaming a loaded DLL) and call the delete strategy again.
   - If that fails too, add the folder to `.pending` and leave it out of `installed[]`. The answer stays `ok` and says "<folder> is removed at the next game start." For update it names the new version as installed. Such an answer ends with "Restart the game to apply." instead of "Reload mods to apply.", because a mod reload would load the leftover folder again. If the removal fails again at the next start, the folder leaves `.pending` and counts as installed again (see Startup step 3).
6. Native stubs. `RunFrame`, `OnSqvmCreated`, `OnSqvmDestroying` and `OnLibraryLoaded` point to a `ret` stub, `Unload` to `xor eax, eax; ret`. Both live in memory from `VirtualAlloc`, switched to `PAGE_EXECUTE_READ`. The game's main thread then never enters the .NET runtime every frame and never waits for its garbage collector. `Finalize` stays managed. It runs once and releases the log thread.
7. HTTP. One `HttpClient` per core with gzip and Brotli decompression and the User-Agent `Tojioo.ModBrowser/<version>`. The parsed catalog is cached for 5 minutes.
8. Every `[UnmanagedCallersOnly]` method with code that can throw catches everything. The loop catches everything per tick. The log thread catches everything per line. An exception escaping any of them would end the game.
9. Logging never blocks. `Log` adds to a bounded queue of 256 lines and drops new lines when full. Its own thread waits for `Finalize`, then writes the lines through `NSSys001`.

## UI

`mod.json` gets `"PluginDependencies": [ "MODBROWSER" ]`. Northstar defines `MODBROWSER` as an int, 1 while a loaded plugin reports that dependency name, else 0. The menu reads it with `#if MODBROWSER` and `#else`, as Northstar's docs show.

| State | When | Status line | Actions |
|---|---|---|---|
| Missing | `MODBROWSER` is 0 | "ModBrowserPlugin.dll not loaded. Reinstall Tojioo-ModBrowser, then restart the game." | Install and Uninstall hidden, details show "Installed version unknown without the plugin." No status request |
| Checking | Menu opened with the plugin loaded, status request sent | "Reading installed packages..." | Disabled |
| Ready | A response arrived, versions match | Hidden | Enabled |
| Not answering | A status or action request timed out | "ModBrowser plugin is not answering." | Disabled |
| Version mismatch | A response's `version` differs from the version of the enabled `Tojioo.ModBrowser` entry in `NSGetModsInformation()` | "ModBrowser plugin <v> differs from the mod <v>. Restart the game." | Disabled |

Transitions:
- An action timeout sends one status request at once and sets Not answering.
- While Not answering, a status request goes out every 5 s until the menu closes. The status line keeps the Not answering text meanwhile.
- Any response moves to Ready or Version mismatch.

Also:
- Timeouts stay: status 2 s, install and update 120 s, uninstall 10 s.
- The receiver script's timeout text becomes "No answer from the ModBrowser plugin after <n> s."
- `LabelReceiverStatus` becomes `LabelPluginStatus`. Texts the player sees say "plugin". Code names keep "receiver" for the core.
- The comment on the blocked list in `modbrowser_catalog.nut` says "plugin".

## Debug mode

On with `-modbrowser-debug` in game or `--debug` in the test host. The ready line says so. It logs the request text, catalog fetched or cached, download URL and size, staging path, the move into `packages` with retries, delete results, pending removals and response retries. Failures log `exception.ToString()`. Request files are not kept, so tests behave the same with and without it.

## Tests

- `plugin/ReceiverHost.cs <profileFolder> [--debug]` runs the core until Ctrl+C.
- `Test-Receiver.ps1`:
  - Starts the host with `<temp game>\R2Northstar` and polls its redirected stdout every 250 ms for the ready line. If the host exits first or 120 s pass, it fails and prints the host's stderr.
  - Creates `save_data\Tojioo.ModBrowser` only after the ready line, so every run covers a fresh profile.
  - The guard checks for a running `ReceiverHost`. The fake `NorthstarLauncher.exe` and `--permanent-delete` go away.
- The 22 existing checks stay, with two adjustments. The first status request in `1-Status.ps1` uses the normal timeout and loses its compile remark. The check that the claimed request file is gone polls up to 2 s, because the core now deletes it after the response.
- New checks:
  - Status `version` equals `Version` in `mods/Tojioo.ModBrowser/mod.json`.
  - Uninstall with a file in the package held open (`FileShare.None`) answers `ok` with "removed at the next game start". The folder is in `.pending` and missing from `installed[]`. After the handle is released and the host restarted, the folder is gone and `.pending` is empty.
  - `response.json` held open with `FileShare.Read` for 3 s while a request is written: the answer arrives after the release.
  - A second host on the same profile, started without rebuilding, prints `profile already in use`. Its output has no request lines, and the first host keeps answering.
  - Broken install: a file (not a folder) with the target folder's name sits in `packages`, for a package whose dependencies are all installed. Download and extraction succeed, the move fails, the answer is `failed`, no package folder appears, and `.staging` is absent or empty.
- In-game checks for code only the plugin runs:
  - Load line with `MODBROWSR` after Northstar's plugin load, ready line.
  - Log `Plugin Constant MODBROWSER defined by Tojioo.ModBrowser`.
  - States Missing (DLL removed) and Ready.
  - Install, uninstall to the Recycle Bin.
  - Update or uninstall of a package with a loaded plugin DLL: the DLL lands in `.trash`, the folder in the Recycle Bin or in `.pending`, and the next start empties both.
  - "Mods neu laden", console selection during a request.
  - `unload_plugins` logs "can't be unloaded".
  - `-modbrowser-debug` in `ns_startup_args.txt` turns debug on.
  - Clean quit, a non-default `-profile=`.

## Dev workflow

- Requires .NET SDK 10.0.405 or newer, pinned in `global.json` with `rollForward: latestFeature`.
- `tools/Deploy-Plugin.ps1 [-GameFolder <path>]`. The default comes from Steam: the registry, `libraryfolders.vdf` and the app manifest, as the old receiver did.
  - Refuses while `NorthstarLauncher` or `Titanfall2` runs.
  - Puts the Visual Studio Installer folder on PATH (for `vswhere.exe`).
  - Publishes `plugin/ModBrowserPlugin.cs` into `artifacts/plugin` and copies the DLL and PDB to `R2Northstar\plugins`.
- `.gitignore` gets `artifacts/`.
- The game's junction `R2Northstar\mods\Tojioo.ModBrowser` moves to `<repo>\mods\Tojioo.ModBrowser`.
- Version 0.3.0 in `mods/Tojioo.ModBrowser/mod.json` and in `plugin/Core/Receiver.cs`.