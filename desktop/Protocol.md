# JimmCL:// links on Windows

Adapted from leaf-CatLin's [PR #31](https://github.com/J1mmyGu0/JimmCL/pull/31), with current navigation integration, bounded forwarding and cancellation, and deferred delivery after dialogs close.

JimmCL registers its custom URI scheme for the current Windows user (`HKCU\Software\Classes\JimmCL`) each time it starts normally. The launcher is distributed as a portable ZIP or single EXE, so there is no installer: run JimmCL once after moving it to register the new path. The registration points directly at the current `JimmCL.exe` and includes `"%1"`; it never invokes a shell or another program.

## Open a page

Run the new Windows build once. Press **Win + R**, paste `JimmCL://network` or `JimmCL://setting/language`, and press Enter. To bring the launcher forward without changing the current page, use `JimmCL://open`.

Each group link opens its default page. Add a slash and a subpage to jump directly to an English menu item. For example, `JimmCL://network/servers` opens Servers, and `JimmCL://setting/network` opens the multiplayer preferences.

| Group link | Default page | Subpages |
| --- | --- | --- |
| `JimmCL://play` | Play | `home`, `select-version`, `version-settings`, `mods`, `accounts`, `activity`, `running-tasks` |
| `JimmCL://download` | Minecraft | `minecraft`, `horizon`, `lunar`, `mod`, `horizon-mod`, `modpacks`, `data-packs`, `resource-packs`, `shaders`, `worlds`, `plugins`, `skins` |
| `JimmCL://network` | Networks | `networks`, `multiplayer`, `servers` |
| `JimmCL://more` | About & credits | `about`, `help`, `toolbox`, `migration` |
| `JimmCL://me` | Me (local play statistics) | — |
| `JimmCL://setting` | Launch settings | `launch`, `multiplayer`, `personalization`, `other`, `language`, `updates` |
| `JimmCL://wardrobe` | Local wardrobe | `skins`, `capes` |

`home` and `launch` also open Play. `resources` opens Downloads. `social` and `networks` open Networks, including a detached network window. `link` and `multiplayer` retain their original Rooms destination. `profile` opens Me. `settings` and `setup` open Settings.

`JimmCL://mods` opens installed Mods, while `JimmCL://download/mods` searches the catalog. `JimmCL://skins` opens the online skin catalog, while `JimmCL://wardrobe/skins` opens the local wardrobe. Resource terms and first-visit notices still apply.

The original direct page IDs remain valid, including `instances`, `instance`, `online-tasks`, `install`, `browse`, `pack`, `datapack`, `resourcepack`, `shader`, `world`, `plugin`, `friends`, `rooms`, `link-settings`, `appearance`, `system` and `tools`. Scheme, group, subpage and `q` are case-insensitive. A trailing slash is optional. Fragments, extra path segments, ports, user info and unknown query parameters are rejected.

## Query actions

`q` fills the search field and starts a search on the resource search pages: `browse` (Mod), `pack` (Modpacks), `datapack`, `resourcepack`, `shader`, `world`, and `plugin`.

- `JimmCL://browse?q=fabric%20api`
- `JimmCL://download?q=jei` (the `download` alias is treated as Mod search when `q` is present)
- `JimmCL://download/resourcepack?q=faithful`
- `JimmCL://download/modpacks?q=sky%20block`

`q` must be non-empty, at most 80 characters after URL decoding, and is the only accepted query parameter. Unknown pages or parameters show "Unrecognized JimmCL link." and leave the current page unchanged. A search uses the launcher's configured catalog providers; a URI cannot supply a download URL, start Minecraft, install files, or execute commands.

## Single instance and removal

- If JimmCL is already running, the new process sends the URI over a per-user/session named pipe and exits. The running window is restored and navigated on its UI thread. If forwarding fails, the new process exits using the old "already running" behavior.
- `--unregister-protocol` removes the registration only when its command still points at the current `JimmCL.exe`: run `JimmCL.exe --unregister-protocol` before deleting a moved copy or an old install. The command exits 0 when removed and 1 when nothing owned by this EXE was found.
- Windows and browsers may show their own confirmation when a custom scheme is opened for the first time. If the portable folder was deleted without unregistering, the stale registry entry remains until removed (or overwritten by running JimmCL again).
- This registration is Windows-only. Linux `.desktop` and macOS bundle URI handlers are not changed by this feature.
