# Browser UI design

Date: 2026-12-08. Status: approved, not implemented.

## Goal

Browse, install, update and uninstall Thunderstore packages from a menu inside Titanfall 2 (Northstar), without switching to FlightCore.

## Scope

In v1:
- Menu opened from a "Browse Thunderstore" footer button in Northstar's Mods menu.
- List and details layout like the Mods menu.
- Search by name and owner, category filter, sort by downloads, last updated or name.
- NSFW and deprecated packages hidden.
- Installed state and update detection.
- Install with dependencies, update, uninstall.
- Receiver status shown, actions disabled while it is offline.

Out of v1:
- Starting the receiver automatically.
- Localisation. UI text is English.
- Package icons.
- Mods copied by hand into `R2Northstar\mods`. They don't count as installed.
- Rolling back dependencies after a failed install.
- Finding EA app installs. The receiver takes the game folder as argument instead.

## Decisions

| Topic | Decision | Reason |
|---|---|---|
| Entry point | Footer button in the Mods menu | Overrides no Northstar file, survives Northstar updates |
| Layout | Copy of Northstar's `modlist.menu` | Looks native, known to work |
| Catalog | Game fetches and filters the Thunderstore list itself | Browsing works without the receiver, filters react without round trips |
| Receiver liveness | Status request when the menu opens | No constant writes, the answer carries the installed list |
| Local HTTP instead of files | Rejected | Needs `-allowlocalhttp`, which opens the local network to every installed mod |

## Components

| File | Job |
|---|---|
| `mod.json` | Registers the scripts. No console commands. |
| `mod/resource/ui/menus/modbrowser.menu` | Layout, based on `modlist.menu` from R2Northstar/NorthstarMods (MIT header). Adds Install, Update, Uninstall and Thunderstore page buttons, a category switch and a sort switch. |
| `mod/scripts/vscripts/ui/modbrowser_menu.nut` | Registers the menu (UICallback Before), adds the footer button to `ModListMenu` (UICallback After), draws the list, applies filters and sort, shows details, handles buttons. |
| `mod/scripts/vscripts/ui/modbrowser_catalog.nut` | Fetches `https://northstar.thunderstore.io/api/v1/package/` with `NSHttpGet`, decodes it into package structs, caches them for the session. |
| `mod/scripts/vscripts/ui/modbrowser_receiver.nut` | Request channel: sends one request at a time, waits for the matching response, reports timeouts. |
| `receiver/Receiver.cs` | Handles status, install, update and uninstall requests. |

Package struct fields: full name, owner, name, latest version, description, total downloads (sum over versions), last updated date, categories, dependencies, Thunderstore page URL.

## Protocol

Files live in `R2Northstar\save_data\Tojioo.ModBrowser`.

Request, written by the game as `request.json`:

```json
{ "id": "1765190000-3", "type": "install", "package": "Owner-Name" }
```

`type` is `status`, `install`, `update` or `uninstall`. `package` is empty for `status`. The id is a timestamp plus a counter. It only has to be unique.

Response, written by the receiver as `response.json` (temp file, then rename):

```json
{ "id": "1765190000-3", "status": "ok", "message": "Installed 2 packages.", "installed": [ { "package": "Owner-Name", "version": "1.0.7" } ] }
```

`status` is `ok`, `rejected` or `failed`. Every response carries the full installed list.

Rules:
- The game deletes `response.json` before writing a request and accepts only a response with its own id.
- The receiver checks every 0.5 s and renames `request.json` to `request.processing` when it takes it, so a request written meanwhile waits its turn.
- Timeouts in the game: status 2 s, install and update 120 s, uninstall 10 s.
- After a timeout the game sends a status request and takes the installed list from it, because the action may still have finished.

Receiver behaviour:
- Installed list: folder names in `R2Northstar\packages` with the pattern `Owner-Name-Version`.
- Install: resolves dependencies recursively and installs each in its latest version. Dependencies on blocked packages (including `northstar-Northstar`) and on installed packages are skipped. Deprecated dependencies are installed, otherwise the package could never work. Dependencies install before the package. If one fails, the package is not installed, finished dependencies stay.
- Update: installs the latest version, then moves older folders of the same package to the Recycle Bin. A failed install leaves the old version in place.
- Uninstall: moves all `Owner-Name-*` folders to the Recycle Bin. Dependencies stay.
- Rejects as requested package: unknown packages, blocked packages (`northstar-Northstar`, `northstar-NorthstarReleaseCandidate`, `ebkr-r2modman`), deprecated packages, packages without versions.

## UI

- First open: "Loading Thunderstore..." while the list loads. A status request runs in parallel.
- Status line at the top: "Receiver connected" or "Receiver not running" with the start command.
- List: 15 rows, scrolling like the Mods menu. Marker per row: green for installed, yellow for update available.
- Filters: search box (name and owner), category switch (All plus Thunderstore categories), sort switch (Downloads, Last updated, Name), clear button.
- Details: name, owner, version (for example "1.0.5 installed, 1.0.7 available"), downloads, last updated, categories, dependencies, description.
- Buttons: Install when not installed, Update when a newer version exists, Uninstall when installed, Thunderstore page always. Install, Update and Uninstall are disabled while the receiver is offline or a request runs.
- After an action: the result shows in the details. A "Reload mods" footer button calls the reload. The catalog loads again after the reload.

Version comparison splits at dots and compares the parts as numbers.

## Errors

- Thunderstore fails to load (HTTP error, decode failure): the list area shows the reason and a Retry button.
- Receiver timeout or failure: message in the details, then a status request.
- Every JSON field is checked before use. Entries with missing fields are skipped, because a script error breaks the whole UI VM.

## Testing

Receiver: `tests\Test-Receiver.ps1` builds a temporary game folder with a dummy `NorthstarLauncher.exe`, starts the receiver with that folder as argument and sends requests. Cases:
- status on an empty profile
- install of a package with dependencies
- install of an installed package
- update with an older version present
- uninstall
- rejected packages

UI, manual checklist in game:
- Browse button opens the menu.
- Loading text, then the list.
- Search, category and sort change the list.
- Details match the selected package.
- Install, Update and Uninstall each work and change the markers.
- With the receiver stopped: status line says so, buttons are disabled.
- Reload mods reloads and the browser opens again.

## Follow-ups

- Receiver starts by itself.
- German localisation.
- Package icons.