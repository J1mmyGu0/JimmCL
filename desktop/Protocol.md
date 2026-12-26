# JimmCL:// links on Windows

JimmCL registers its custom URI scheme for the current Windows user (`HKCU\Software\Classes\JimmCL`) each time it starts normally. The launcher is distributed as a portable ZIP or single EXE, so there is no installer: run JimmCL once after moving it to register the new path. The registration points directly at the current `JimmCL.exe` and includes `"%1"`; it never invokes a shell or another program.

## Routes

Scheme, host, subpage and `q` are case-insensitive. A trailing `/` is accepted. Fragments, extra path segments, ports, user info and unknown query parameters are rejected.

| Link | Destination |
| --- | --- |
| `JimmCL://` or `JimmCL://open` | Bring the launcher to the front; do not change the page |
| `JimmCL://home` (alias `play`, `launch`) | Play page |
| `JimmCL://download` (alias `resources`) | Resources → Minecraft (`install`) |
| `JimmCL://setup` | Settings → Launch (`settings`) |
| `JimmCL://link` (alias `multiplayer`) | Multiplayer → Rooms (`rooms`) |
| `JimmCL://more` | More → Help (`help`) |

Direct page ids work too: `home`, `instances`, `instance`, `mods`, `accounts`, `activity`, `online-tasks`, `install`, `horizon`, `lunar`, `browse`, `horizon-mod`, `pack`, `datapack`, `resourcepack`, `shader`, `world`, `plugin`, `skins`, `rooms`, `servers`, `settings`, `link-settings`, `appearance`, `system`, `language`, `updates`, `help`, `about`, `tools`, `migration`.

Subpages use the existing page id, for example `JimmCL://setup/language`, `JimmCL://more/about`, or `JimmCL://download/resourcepack`. For aliases that are also groups, the subpage is the second path segment.

## Query actions

`q` fills the search field and starts a search on the resource search pages: `browse` (Mod), `pack` (Modpacks), `datapack`, `resourcepack`, `shader`, `world`, and `plugin`.

- `JimmCL://browse?q=fabric%20api`
- `JimmCL://download?q=jei` (the `download` alias is treated as Mod search when `q` is present)
- `JimmCL://download/resourcepack?q=faithful`

`q` must be non-empty, at most 80 characters after URL decoding, and is the only accepted query parameter. Unknown pages or parameters show "Unrecognized JimmCL link." and leave the current page unchanged. Links never start Minecraft, start a download, execute commands or fetch a URL.

## Single instance and removal

- If JimmCL is already running, the new process sends the URI over a per-user/session named pipe and exits. The running window is restored and navigated on its UI thread. If forwarding fails, the new process exits using the old "already running" behavior.
- `--unregister-protocol` removes the registration only when its command still points at the current `JimmCL.exe`: run `JimmCL.exe --unregister-protocol` before deleting a moved copy or an old install. The command exits 0 when removed and 1 when nothing owned by this EXE was found.
- Windows and browsers may show their own confirmation when a custom scheme is opened for the first time. If the portable folder was deleted without unregistering, the stale registry entry remains until removed (or overwritten by running JimmCL again).
- This registration is Windows-only. Linux `.desktop` and macOS bundle URI handlers are not changed by this feature.
