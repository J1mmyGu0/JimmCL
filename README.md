<p align="center"><img src="assets/jimmcl-logo.png" width="104" alt="JimmCL"></p>

<h1 align="center">PCL-JimmCL</h1>

<p align="center"><a href="README.md">English</a> · <a href="README.zh-CN.md">简体中文</a> · <a href="README.zh-TW.md">繁體中文</a></p>

<p align="center"><strong>A few things I wanted in PCL, one small change at a time.</strong></p>
<p align="center"><a href="https://github.com/J1mmyGu0/JimmCL/releases/latest">Download on GitHub</a> · <a href="https://gitcode.com/J1mmyGu0/JimmCL/releases">GitCode mirror</a> · <a href="https://github.com/J1mmyGu0/JimmCL/issues">Report an issue</a></p>

JimmCL is a launcher for Minecraft Java Edition on Windows. **叶满径** maintains it independently as a fork of [Plain Craft Launcher](https://github.com/Meloong-Git/PCL) by **龙腾猫跃**.

**Coming from PCL?** Pick a world to explore, try a new skin, or invite someone into a single-player save. Start wherever you like.

[Clients](#clients) · [Resources](#resources) · [Skins and capes](#skins) · [Rooms](#rooms) · [Servers and plugins](#servers) · [Migration](#move) · [Appearance](#look) · [Toolbox](#tools) · [Updates](#updates)

![Snow falls across the Christmas Eve title bar. The JimmCL wordmark slides right to reveal PCL-JimmCL on hover. The pointer then reveals Launch, Resources, Multiplayer, Settings and More in order.](assets/screenshots/title-snow-1.3.001.gif)

### What changes from PCL?

This guide compares JimmCL with the [PCL 2.99.1.1 source it builds on](https://github.com/Meloong-Git/PCL/tree/827f9a387edb6b54df53ed1edc0c1e07504c7b93). Java Edition launch, Microsoft sign-in, Java management, instance isolation, the standard mod manager and modpack export come from PCL.

| What you want to do | What JimmCL adds or changes |
| --- | --- |
| Try another client | Multiple Horizon instances, a dedicated mod browser and manager, Lunar profiles and their mod folders |
| Find resources | A third mod source, world installation, server-aware plugin downloads and a wardrobe for LittleSkin skins |
| Play together | Terracotta rooms, local Java servers, Lolia port forwarding and quick access to connection details |
| Bring your setup | Separate launcher data, a migration preview and an optional move of your game folder |
| Make it yours | Three languages, independent regional formats, two font settings, server MOTD previews and compact navigation |
| Maintain your installation | Toolbox features restored in this build, separate updates, backups and launcher packaging |

> These are captures of the Windows app. The mod and world lists, Horizon catalog, rooms and servers use sample data. Project names, counts and addresses in those examples are illustrative. Click an image to enlarge it.

<a name="clients"></a>

## One build, two ways to play

Browse Windows x64 nightly builds under **Resources → Horizon**. Download one, then choose it in the version picker on the launch page. On first launch, JimmCL prepares missing Minecraft files, libraries, assets and Java 25. You can follow or cancel preparation. Horizon itself is written in Rust.

| Horizon instance settings and folder shortcuts | Lunar installation status and official installer |
| :---: | :---: |
| ![Horizon instance settings and folder shortcuts](assets/screenshots/horizon.png) | ![Lunar installation status and official installer](assets/screenshots/lunar.png) |

- **Install a second copy** of the same build to keep a survival world apart from a mod experiment. Each instance has its own saves and mods. Instances of the same build share prepared resources. Rename, favorite or open a folder from the overview. Removing an instance keeps its saves and mods. The last removal clears that build’s shared resources.
- **Find mods** under **Resources → Horizon Mod**. Search by name, filter by category, browse pages and open a version to install it in a specific instance. In the mod manager, select several entries to enable, disable or remove them together. The demo searches for `Zoom` and resets the filters.
- **Before launching** — Files live in `.horizionminecraft`. Horizon requires Microsoft sign-in with an account that owns Minecraft. Install content mods directly. Native mods are browse-only here and require Horizon Launcher’s Rust toolchain to install.

![Filtering the sample Horizon catalog for Zoom and resetting the search](assets/screenshots/search.gif)

**Resources → Lunar** opens the official installer and can refresh installation status. Create a profile in Lunar Client, then select and launch it from JimmCL. The overview shows Lunar’s version notes. Use the familiar mod manager and download mods into that profile’s folder. If it has no folder yet, launch it once in Lunar. The page also links to the third-party NoMoreLunarPlus project. Modifying Lunar invalidates its original signature.

<a name="resources"></a>

## From a ZIP to the Singleplayer menu

| One list for all three mod sources | CurseForge worlds ready to install in a game instance |
| :---: | :---: |
| ![One list for all three mod sources](assets/screenshots/mods.png) | ![CurseForge worlds ready to install in a game instance](assets/screenshots/world.png) |

**Mods** — Choose **All** in **Resources → Mods** to search CurseForge, Modrinth and 构筑者 together, or pick one source. Filter by name, version, loader and category. The third source uses the same project details, version groups and download list. Reopening the project refreshes its versions. Official JimmCL builds include the read-only source configuration.

**Worlds** — Under **Resources → Worlds**, open a map, choose a file and select the game instance. JimmCL downloads to a temporary folder, unpacks the ZIP and looks for `level.dat`. It installs each world folder under that instance’s `saves`. Open Singleplayer to find it.

One archive can hold several worlds, even inside a wrapper folder. Reinstalling adds a number to the new folder, leaving the original intact. Here’s what happens to two of the example worlds above.

```text
collection/灯塔群岛/level.dat  →  saves/灯塔群岛/level.dat
collection/雪原车站/level.dat  →  saves/雪原车站/level.dat
灯塔群岛 installed again       →  saves/灯塔群岛 (2)/level.dat
```

<a name="skins"></a>

## What will you wear today?

| LittleSkin search with front and back previews | Preview, rename or apply a skin in the wardrobe |
| :---: | :---: |
| ![LittleSkin search with front and back previews](assets/screenshots/skin.png) | ![Preview, rename or apply a skin in the wardrobe](assets/screenshots/wardrobe.png) |

1. **Resources → Skins** — Search LittleSkin by name and sort by favorites or date. Check the author and model, visit the original page, save a PNG, add it to your wardrobe or apply it.
2. **Launch → Microsoft account → Wardrobe** — Import local skins, switch between classic Steve and slim Alex arms, preview both sides, rename files or open their folder. Before changing your skin, JimmCL backs up the current one or records that you used the default.
3. **Wardrobe → Capes** — Refresh and preview the Java Edition capes you own, equip one or take it off. Applying a skin or cape changes the selected Microsoft account’s in-game appearance.

<a name="rooms"></a>

## Invite friends into a single-player save

Open your single-player world, press Esc and choose **Open to LAN**. In JimmCL, open **Multiplayer**, create a [Terracotta](https://github.com/burningtnt/Terracotta) room and send the invitation to your friends. They can paste the whole message to join.

![Host a LAN world or paste an invitation to join a Terracotta room](assets/screenshots/rooms.png)

JimmCL downloads and verifies Terracotta the first time you use it. Keep the launcher running while you play. It manages the room as you enter and leave the game. Legacy invitation codes and manual node settings have been retired.

Set an optional nickname and see who’s in the room. After joining, choose the LAN world under Multiplayer or copy the address for Direct Connection. The host can close the room and guests can leave individually.

<a name="servers"></a>

## Run a dedicated server

### Choose server software and a connection method

Go to **Multiplayer → Server → New server**. Pick a version, port and memory limit, then review and accept the Minecraft EULA. JimmCL prepares Java and the server files for Vanilla, Fabric, Paper, Forge and NeoForge. You can also supply a standalone server JAR.

| Create a server | Share a public address |
| :---: | :---: |
| ![Server software, game version and connection options](assets/screenshots/server.png) | ![Select a TCP tunnel under the host’s Lolia account](assets/screenshots/lolia.png) |

- **Room code** — Start the server and create a Terracotta room to invite friends.
- **Public address** — Choose [Lolia](https://lolia.link/). JimmCL copies your device code when you sign in. Authorize your account, select a TCP tunnel pointing to your server port and start forwarding. Traffic counts against your account. Consider enabling the allowlist. Sign-in credentials are encrypted locally and you can sign out at any time.
- **Server controls** — Read the console, send commands and open server files. Stop the server to change the player limit, difficulty, game mode, PvP, allowlist or server description. Archived servers go to `JimmCL/Servers/Archive`.

Online authentication is enabled by default. Use the console for startup logs and commands. Open the server, world or mod folders directly. Create another server to switch software or game versions.

### Install plugins in the right place

Pick a file under **Resources → Server plugins**. JimmCL shows compatible servers and preselects the one you were managing or the last compatible server you started successfully. You can also save the file elsewhere.

![Search plugins and manage several selections at once](assets/screenshots/plugins.png)

On Paper and custom servers with a plugins folder, you can search, install local files or download new plugins. Stop the server before enabling, disabling or moving several plugins to the Recycle Bin at once.

Plugins come from CurseForge and Modrinth. For example, open a Paper server’s plugin manager, choose to download a new plugin and select that server when installing it. Return to the manager to check which plugins are enabled.

### Connection details on any page

Click the round task button in the lower right to copy a room code, local server address or Lolia public address. You can also track downloads and cancel a launcher update in progress.

![Room and server tasks alongside download progress](assets/screenshots/tasks.png)

<a name="move"></a>

## Try JimmCL alongside PCL

JimmCL keeps separate preferences, caches, login data and instance settings. If you select the same game directory in both launchers, they share the mods and saves in it.

![Preview a PCL import before deciding whether to move the game folder](assets/screenshots/migration.png)

- **Bring your preferences** — In **More → Data migration**, select the old `PCL` folder and preview the import. Bring over preferences, game paths, backgrounds, music, homepage, title image and custom hints. Existing settings and files take priority. Accounts and tokens stay behind. The launcher refreshes immediately.
- **Move the games too** — Close games and other launchers and finish any downloads. Selecting the move option **relocates** `.minecraft` to `JimmCL/Minecraft` on the same drive. No second copy remains at the old path. A different drive or existing game data at the destination causes the move to be skipped.
- **Share a modpack** — Include the launcher to bundle your current `JimmCL.exe`, terms and third-party notices. Recipients review the terms themselves. Leave the launcher unchecked for `.mrpack` export.

<a name="look"></a>

## English menus with your own date format

| Interface language and regional format | Original blue and Christmas Eve themes, independent fonts and a server MOTD preview |
| :---: | :---: |
| ![Interface language and regional format](assets/screenshots/language.png) | ![Original blue and Christmas Eve themes, independent fonts and a server MOTD preview](assets/screenshots/fonts-christmas-eve.png) |

- **Settings → Language** — Follow the system or select English, Simplified Chinese or Traditional Chinese. Pick a separate regional format for mainland China, Taiwan, the US or the UK. Built-in help and tutorials are translated. Your instance names stay as you wrote them.
- **Settings → Personalization** — Set or reset the launcher font and server MOTD font independently. Enter a Java server address to read and preview its message. New installs use Christmas Eve by default. You can switch to Original blue here.
- **Title bar** — With the Christmas Eve theme, snow drifts behind the icons at different speeds. Turn off animations to keep the snow still. Hover over JimmCL to reveal **PCL-JimmCL**. Hover over any of the five icons to reveal its label. Hidden tabs leave the others centered. Detail pages use the title bar for a back arrow and page name. Long version names, launch steps and download speeds end in an ellipsis when space runs out.

<a name="tools"></a>

## There’s a button labeled “Do not click”

Open **More → Toolbox** and click Echo Cave. Watch the next of 735 original PCL messages appear one character at a time.

![A click reveals the next message in Echo Cave](assets/screenshots/echo.gif)

- **Daily luck and Do not click** — Each computer gets one score per day. To undo the surprise, press Esc, click again or wait a few seconds.
- **Memory and cleanup** — Memory optimization results depend on your system. Review logs, crash reports, debug output and expired temporary downloads before moving them to the Recycle Bin. Cleanup leaves worlds, mods, settings and screenshots alone.
- **Custom downloads** — Paste an HTTP or HTTPS link, check the suggested filename and pick a folder. Track or cancel the multithreaded download and open the destination folder.
- **Launch tips** — Keep the built-in tips or add your own lines to `JimmCL/hints.txt`.

<a name="updates"></a>

## Read what changed before updating

![Choose an update source and schedule, check manually or read the release notes](assets/screenshots/updates.png)

In **Settings → Software update**, let JimmCL choose the source or select GitHub or GitCode. Download in the background and install on exit, get notifications only or disable automatic checks. Manual checks and release notes remain available. JimmCL checks file size and SHA-256 and keeps a backup of the previous executable. The updater treats v1.3.001 as a revision between v1.3.0 and v1.3.1. You can read the release notes before and after updating.

The standalone Microsoft app preview has been discontinued. Stable builds retain the Microsoft sign-in configuration from v1.0.18. See the [feature notes in Chinese](https://github.com/J1mmyGu0/JimmCL/blob/jimmcl-legacy/official-port/FEATURES.md) for more details.

## Credits

Original author **龙腾猫跃** · [Support PCL](https://meloong.com/afd/a/LTCat) · Contributing developer **HerobrineXia**

Thanks to MeloongCore, Terracotta (Burning_TNT), EasyTier, BMCLAPI, MC 百科 and all contributors. Patrick’s PCL hexagon icon inspired the J logo. Original credits and [licenses](LICENCE) are preserved. Please report JimmCL issues in this repository.
