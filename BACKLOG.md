# ModBrowser Backlog

IDs count up in order of creation and never change. Work follows the **work order** (subdomains, top to bottom); `#` is the position inside a subdomain.

Type: **Story** (a normal item) · **Bug** (something broken) · **Feature** (larger work, split into stories when it is next; it depends on those stories).

**Depends on** lists items that have to be done first; items from other backlogs by their ID (e.g. HUB-12).

## Work order

1. Browser › Settings
2. Packages › Installs
3. Browser › List
4. Packages › Dependencies
5. Menus › Mods menu

Version 1.1.0 covers MB-14, MB-15, MB-12, MB-13, MB-07, MB-08 and MB-05.

## Browser

### Settings

| #  | ID    | Type    | Item | Notes | Depends on |
|----|-------|---------|------|-------|------------|
| 1  | MB-14 | Story   | Mod Settings switches | "Show NSFW mods" and "Show deprecated mods" in Northstar's Mod Settings menu. Both kinds are hidden today. The plugin refuses deprecated packages itself, so that rule has to follow the switch. |  |
| 2  | MB-15 | Story   | Mark verified mods | Mark the mods of Northstar's verified list (`verified-mods.json` in `R2Northstar/VerifiedMods`) in the list, and add a "Verified only" switch. | MB-14 |

### List

| #  | ID    | Type    | Item | Notes | Depends on |
|----|-------|---------|------|-------|------------|
| 1  | MB-05 | Story   | "Installed" category | A category after "All" that shows only installed packages, with available updates first. |  |
| 2  | MB-04 | Story   | Smooth mouse wheel scrolling | The list jumps 5 entries per notch and feels jerky. |  |

## Packages

### Dependencies

| #  | ID    | Type    | Item | Notes | Depends on |
|----|-------|---------|------|-------|------------|
| 1  | MB-06 | Story   | Install and uninstall with or without dependencies | "Install" and "Uninstall" only touch the mod itself. "Install with dependencies" and "Uninstall with dependencies" show only when there are dependencies to add or remove, and the install one comes first. Uninstalling with dependencies keeps those another installed mod needs, and shows what it will remove before it does. "Install" names the missing dependencies, "Uninstall" names the mods that still need the removed one. "Update" only adds dependencies that are new in the updated version. Deprecated dependencies are skipped and named. |  |

### Installs

| #  | ID    | Type    | Item | Notes | Depends on |
|----|-------|---------|------|-------|------------|
| 1  | MB-12 | Story   | Keep the reload hint until the mod is loaded | "Reload mods to apply." shows once after an install. Selecting the mod again shows nothing, although it is not loaded yet. Keep the hint on the mod until it is loaded. |  |
| 2  | MB-13 | Story   | No reload hint for mods that were never loaded | Uninstalling a mod that was installed but never loaded answers "Removed X. Reload mods to apply." No reload is needed then, so answer only "Removed X." |  |
| 3  | MB-07 | Story   | Restart hint for plugin packages | Northstar loads plugins only at start, so packages that ship `plugins\*.dll` should answer "Restart the game to apply." instead of "Reload mods to apply." |  |
| 4  | MB-08 | Story   | Installs beyond the deadline | One request may take 110 s today, so large packages fail on slow connections (about 140 MB at 10 Mbit/s). Idle timeout or progress answers. |  |
| 5  | MB-16 | Story   | Install a specific version | Only the latest version can be installed today, but servers require an exact one. Let the user pick a version, and replace the installed one. |  |

## Menus

### Mods menu

| #  | ID    | Type    | Item | Notes | Depends on |
|----|-------|---------|------|-------|------------|
| 1  | MB-11 | Feature | Merge the browser with the Mods menu | One menu for browsing, installing, updating, uninstalling and enabling or disabling mods, replacing the separate "Browse Thunderstore" menu. | MB-05 |

## Done

| ID    | Item | Resolution |
|-------|------|------------|
| MB-01 | Receiver proof of concept | Console commands in game and an external receiver installing through the Safe I/O file channel (2026-12-08). |
| MB-02 | Browser UI | "Browse Thunderstore" menu with list, filters, sorting, details, install, update, uninstall and receiver status, version 0.2.0 (2026-12-09). |
| MB-03 | Plugin receiver | Receiver as a Native AOT Northstar plugin on a shared core with test host, plugin states and version check in the UI, version 0.3.0. Spec `docs/specs/2026-12-09-plugin-receiver-design.md` (2026-12-09). |
| MB-09 | Release tests | Dropped: no scripted in-game release tests while the project has one contributor. A release gets a quick run with the release zip installed as a package instead (2026-12-10). |
| MB-10 | Thunderstore release | Dropped: Thunderstore accepts no in-game mod managers or browsers, also not when it opens up for mod managers again (answer of its moderators, 2026-12-11). Releases stay on GitHub. |