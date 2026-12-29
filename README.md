<p align="center"><img src="assets/jimmcl-logo.png" width="104" alt="JimmCL"></p>

<h1 align="center">PCL-JimmCL</h1>

<p align="center"><a href="README.md">English</a> · <a href="README.zh-CN.md">简体中文</a> · <a href="README.zh-TW.md">繁體中文</a></p>

<p align="center"><strong>A few things I wanted in PCL, one small change at a time.</strong></p>
<p align="center"><a href="https://github.com/J1mmyGu0/JimmCL/releases/latest">Download on GitHub</a> · <a href="https://gitcode.com/J1mmyGu0/JimmCL/releases">GitCode mirror</a> · <a href="https://github.com/J1mmyGu0/JimmCL/issues">Report an issue</a></p>

JimmCL is a Minecraft Java Edition launcher for Windows. **叶满径** maintains this independent fork of [Plain Craft Launcher](https://github.com/Meloong-Git/PCL) by **龙腾猫跃**. **Version 2.0 moves the desktop interface to Avalonia** and keeps support for existing Minecraft folders, saves and per-instance isolation.

Open **Social → Networks** to see who's playing, check their game version or pop a conversation out into a separate window.

![In the Star Blue member list, Maple is playing Fabric 26.3 and accepting join requests](assets/screenshots/avalonia/network.png)

> These screenshots show the current source running on Windows with sample members, messages, search results and server settings. **The member-list join button, Enter to send and the revised online status checks are in testing.** The latest release may look different.

## Meet up in a group

**Radmin LAN connects the computers. JimmCL manages the group.** Join the same private Radmin network, then have one person name a group in JimmCL and send its invite code privately. Everyone else can choose **I have an invite** in the setup guide.

- **Presence** — Blue means online, green means playing and gray means offline. The test build waits for a status update from the other player's launcher. Opening Radmin LAN alone won't trigger a sign-in notification.
- **Groups** — Create several groups and switch between them. Only the selected group is active. Switching groups leaves your Radmin networks unchanged. Right-click a member to pin them. Your nickname and avatar are saved and changes sync to online members. If you choose your Minecraft skin as your avatar, the launcher shares your public player name with group members so they can look up the skin.
- **Chat** — Select a member for a private message or open group chat. Messages are end-to-end encrypted, reach online members only and clear when you exit the launcher. In the test build, Enter sends and multiline pastes become one line.

| Members in a separate window | Group chat | Private chat and delivery status |
| :---: | :---: | :---: |
| ![Pinned members and player status](assets/screenshots/avalonia/members.png) | ![The group agrees on a meeting point](assets/screenshots/avalonia/group.png) | ![Checking game versions with Maple](assets/screenshots/avalonia/chat.png) |

Desktop notifications appear in the bottom-right corner when a member comes online, starts playing, sends a message or invitation, or enters your world. Turn them off in **Network settings**.

<p align="center"><img src="assets/screenshots/avalonia/online.png" width="332" alt="Online and in-game notifications"> <img src="assets/screenshots/avalonia/message.png" width="332" alt="Private message preview"></p>

## When can I join a friend's world?

Green means the game is running. To accept guests, the host must share their game version, allow joining in **Network settings**, then press Esc in a single-player world and select **Open to LAN**. With the updated launcher on both computers, JimmCL detects the world's port and connects through Radmin LAN.

| Set joining permissions | Review a join request |
| :---: | :---: |
| ![Profile and Ask first setting](assets/screenshots/avalonia/profile.png) | ![Approve or decline a request in private chat](assets/screenshots/avalonia/approval.png) |

**Ask first** lets the host approve each request. **Members can join** lets players join directly. Closing the world or choosing **Closed** removes the button. Install a matching game version and mod loader first. These settings control invitations and joining through JimmCL. Only open your world on a trusted network.

## Two more ways to play together

| [Terracotta](https://github.com/burningtnt/Terracotta) rooms | Java servers |
| :---: | :---: |
| ![Create a room or join with an invite](assets/screenshots/avalonia/rooms.png) | ![Choose Paper, the game version and connection method](assets/screenshots/avalonia/server.png) |

Use **Social → Multiplayer** to share a single-player world with a room code. **Social → Servers** lets you run a local Java server, install plugins and configure public access with your own Lolia account.

## Get ready for your next world

| Search three mod catalogs | Skin wardrobe |
| :---: | :---: |
| ![Sample results from Modrinth, CurseForge and Builder](assets/screenshots/avalonia/mods.png) | ![Front and back skin previews](assets/screenshots/avalonia/wardrobe.png) |

- **Mods and worlds** — Search Modrinth, CurseForge and Builder (构筑者) together. Filter by Minecraft version and loader. Install a downloaded world into the selected instance's saves folder.
- **Skins and capes** — Save LittleSkin finds to your wardrobe. Sign in with Microsoft to change your Minecraft skin or equip a cape you own.
- **Other clients** — Install multiple Horizon instances with separate mods, or launch profiles created in Lunar Client. Horizon requires a Microsoft account that owns the game.

## Keep your saves and settings

Use **More → Migration** to preview settings and media from an older launcher. Importing preferences leaves the source intact and excludes accounts and sign-in tokens. Moving the game folder is optional. The standard and Microsoft-only r editions have separate update channels.

| Launch and version selection | Preview an import |
| :---: | :---: |
| ![Fabric 26.3 selected in the standard edition](assets/screenshots/avalonia/home.png) | ![Select an older installation and optionally move the game folder](assets/screenshots/avalonia/migration.png) |

| Star Blue and font settings | Update source and schedule |
| :---: | :---: |
| ![Original Blue and Star Blue with separate interface and MOTD fonts](assets/screenshots/avalonia/theme.png) | ![Update settings and release notes](assets/screenshots/avalonia/updates.png) |

In [Language settings](assets/screenshots/avalonia/language.png), select English, Simplified Chinese or Traditional Chinese and choose regional formatting independently. The separate social window follows your theme.

Choose GitHub, GitCode or automatic source selection for updates. You can also opt for notifications only. While downloads run, browse the original PCL community messages in the [Toolbox](assets/screenshots/avalonia/tools.png).

Social features are in beta. To [report a problem](https://github.com/J1mmyGu0/JimmCL/issues), include your version and steps to reproduce it. Remove invitation codes and account details from screenshots.

## Credits

Original author **龙腾猫跃** · [Support PCL](https://meloong.com/afd/a/LTCat) · Contributing developer **HerobrineXia**

Thanks to MeloongCore, Terracotta (Burning_TNT), EasyTier, BMCLAPI, MC 百科 and all contributors. Patrick’s PCL hexagon icon inspired the J logo. Original credits and [licenses](LICENCE) are preserved. Please report JimmCL issues in this repository.
