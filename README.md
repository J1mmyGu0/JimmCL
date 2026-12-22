<p align="center"><img src="assets/jimmcl-logo.png" width="104" alt="JimmCL"></p>

<h1 align="center">PCL-JimmCL</h1>

<p align="center"><a href="README.md">English</a> · <a href="README.zh-CN.md">简体中文</a> · <a href="README.zh-TW.md">繁體中文</a></p>

<p align="center"><strong>A few things I wanted in PCL, one small change at a time.</strong></p>
<p align="center"><a href="https://github.com/J1mmyGu0/JimmCL/releases/latest">Download on GitHub</a> · <a href="https://gitcode.com/J1mmyGu0/JimmCL/releases">GitCode mirror</a> · <a href="https://github.com/J1mmyGu0/JimmCL/issues">Report an issue</a></p>

JimmCL is a launcher for Minecraft Java Edition on Windows. **叶满径** maintains it independently as a fork of [Plain Craft Launcher](https://github.com/Meloong-Git/PCL) by **龙腾猫跃**.

## Invite friends into your world

Open your single-player world, press Esc and choose **Open to LAN**. In JimmCL, open **Multiplayer**, create a [Terracotta](https://github.com/burningtnt/Terracotta) room and send the invitation to your friends. They can paste the whole message to join.

![Host a LAN world or paste an invitation to join a Terracotta room](assets/screenshots/rooms.png)

JimmCL downloads and verifies Terracotta the first time you use it. Keep the launcher running while you play. It manages the room as you enter and leave the game. Legacy invitation codes and manual node settings have been retired.

## Host a server

Go to **Multiplayer → Server → New server**. Pick a version, port and memory limit, then review and accept the Minecraft EULA. JimmCL prepares Java and the server files for Vanilla, Fabric, Paper, Forge and NeoForge. You can also supply a standalone server JAR.

| Create a server | Share a public address |
| :---: | :---: |
| ![Server software, game version and connection options](assets/screenshots/server.png) | ![Select a TCP tunnel under the host’s Lolia account](assets/screenshots/lolia.png) |

- **Room code** — Start the server and create a Terracotta room to invite friends.
- **Public address** — Choose [Lolia](https://lolia.link/). JimmCL copies your device code when you sign in. Authorize your account, select a TCP tunnel pointing to your server port and start forwarding. Traffic counts against your account. Consider enabling the allowlist. Sign-in credentials are encrypted locally and you can sign out at any time.
- **Server controls** — Read the console, send commands and open server files. Stop the server to change the player limit, difficulty, game mode, PvP, allowlist or server description. Archived servers go to `JimmCL/Servers/Archive`.

## Install plugins in the right place

Pick a file under **Resources → Server plugins**. JimmCL shows compatible servers and preselects the one you were managing or the last compatible server you started successfully. You can also save the file elsewhere.

![Search plugins and manage several selections at once](assets/screenshots/plugins.png)

On Paper and custom servers with a plugins folder, you can search, install local files or download new plugins. Stop the server before enabling, disabling or moving several plugins to the Recycle Bin at once.

## Keep an eye on everything

Click the round task button in the lower right to copy a room code, local server address or Lolia public address. You can also track downloads and cancel a launcher update in progress.

![Room and server tasks alongside download progress](assets/screenshots/tasks.png)

Hover over a navigation icon to reveal its label. Hide any tabs you don’t use and the rest stay centered.

![Navigation labels appear on hover](assets/screenshots/navigation.gif)

## More to explore

- **Resources** — Search CurseForge, Modrinth and 构筑者 together or pick one source. When installing a world, JimmCL extracts the archive and places the actual world folder in `saves`.
- **Horizon and Lunar** — Download and run the Rust-based Horizon client. JimmCL prepares missing game files and the runtime on first launch. Each instance has its own worlds and mods, with a browser for Horizon content mods. You can also download the official Lunar Client installer and launch saved Lunar profiles.
- **Wardrobe** — Search LittleSkin, import or rename skins, preview both sides in 3D and equip or remove Java Edition capes from your Microsoft account.
- **Language and fonts** — Switch between English, Simplified Chinese and Traditional Chinese, including built-in guides. Choose separate fonts for the launcher and server MOTDs.
- **Moving from PCL** — Under **More → Data migration**, preview and import preferences, backgrounds, music and your homepage. Changes apply immediately. You can also opt to **move** `.minecraft` to `JimmCL/Minecraft`. Accounts and credentials stay behind.
- **Tools and updates** — Echo Cave reveals messages one character at a time. Review files before cleanup. Download updates in the background, install on exit and read the release notes before and after each update.

<details>
<summary>Before you start</summary>

Horizon stores its files in `.horizionminecraft`. Online-mode servers require a Horizon account and native mods require Horizon’s build tools. The standalone Microsoft app preview has been discontinued. Stable builds retain the Microsoft sign-in configuration from v1.0.18.

Screenshots use sample accounts, servers and plugins. See the [feature notes in Chinese](official-port/FEATURES.md) for details.

</details>

## Credits

Original author **龙腾猫跃** · [Support PCL](https://meloong.com/afd/a/LTCat) · Contributing developer **HerobrineXia**

Thanks to MeloongCore, Terracotta (Burning_TNT), EasyTier, BMCLAPI, MC 百科 and all contributors. Patrick’s PCL hexagon icon inspired the J logo. Original credits and [licenses](LICENCE) are preserved. Please report JimmCL issues in this repository.
