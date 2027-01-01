<p align="center"><img src="assets/jimmcl-logo.png" width="104" alt="JimmCL"></p>

<h1 align="center">PCL-JimmCL</h1>

<p align="center"><a href="README.md">English</a> · <a href="README.zh-CN.md">简体中文</a> · <a href="README.zh-TW.md">繁體中文</a></p>

<p align="center"><strong>A few things I wanted in PCL, one small change at a time.</strong></p>
<p align="center"><a href="https://github.com/J1mmyGu0/JimmCL/releases/latest">Download on GitHub</a> · <a href="https://gitcode.com/J1mmyGu0/JimmCL/releases">GitCode mirror</a> · <a href="https://github.com/J1mmyGu0/JimmCL/issues">Report an issue</a></p>

JimmCL is a Minecraft Java Edition launcher for Windows, macOS and Linux. **叶满径** maintains this independent fork of [Plain Craft Launcher](https://github.com/Meloong-Git/PCL) by **龙腾猫跃**. **Version 2.0 moves the desktop interface to Avalonia** and keeps support for existing Minecraft folders, saves and per-instance isolation.

**[v2.0.005](https://github.com/J1mmyGu0/JimmCL/releases/latest) · Windows x64 (EXE, .NET 10) · macOS (Apple silicon and Intel) · Linux x64 & ARM64**

## What's new in v2.0.005

- Open **Me** between More and Settings to see playtime this week, this year and all time, plus launch counts. You can also add the weekly chart and launch counts to Home. Records stay on this device. Tracking stops when you quit JimmCL.
- In **Settings → Personalization**, toggle Liquid Glass (Beta), rounded corners and two-column cards independently. Try the [glass preset](docs/themes/jimmcl-glass.json) without changing your blue theme or moving your cards.
- Drop a modpack, mods or a skin onto the window. The wardrobe previews capes and elytra side by side and refreshes your avatar after a skin change. Signing in during a download now explains when to retry.
- On Windows, run JimmCL once to enable [page links](desktop/Protocol.md) such as `JimmCL://network`, `JimmCL://setting` and `JimmCL://me`.

Builder (构筑者) uses unencrypted HTTP. Use another catalog if you cannot verify the download.

<details>
<summary>Which Linux download should I choose?</summary>

Run `uname -m` to check the CPU. Choose **x64** for `x86_64` and **ARM64** for `aarch64`. All packages include .NET 10.

| System | Download |
|---|---|
| Ubuntu or Debian | `.deb` |
| Fedora or compatible RPM systems | `.rpm` |
| Arch Linux or Arch Linux ARM | `.pkg.tar.zst` |
| Standalone file | `.AppImage` (allow execution before opening) |
| Portable folder with in-app updates | `.zip` (extract everything and run `./JimmCL`) |

The matching `.sha256` file verifies your download. For system packages and AppImage, select notification-only updates and install the next package or replace the AppImage yourself.

</details>

[What changed from v1.3.007 to v2.0.001? (简体中文)](docs/whats-new-v2.0.001.zh-CN.md)

<details>
<summary>Mac says “JimmCL is damaged and can’t be opened”</summary>

JimmCL for Mac is not notarized by Apple. Only use this command if you trust the [official release](https://github.com/J1mmyGu0/JimmCL/releases/latest) and the ZIP’s SHA-256 matches its `.zip.sha256` file. Extract the ZIP, move `JimmCL.app` to **Applications**, then run this in **Terminal** and reopen the app.

```sh
xattr -dr com.apple.quarantine "/Applications/JimmCL.app"
```

This removes the download quarantine attribute from JimmCL only. It cannot repair corrupt files. If the checksum differs or macOS warns of malware, do not run the command or open the app. [Apple’s security guidance](https://support.apple.com/en-us/102445)

</details>

![JimmCL home with Fabric 26.3 selected, download shortcuts and a custom note](assets/screenshots/avalonia/home.png)

## Make room for your world

Collapse the sidebar to keep launch, version selection and settings within reach. Open **Add cards** in its own window and drag in Minecraft news, release notes or online friends. Reorder the cards or switch them off. For a personal note or link, the [custom card editor](assets/screenshots/avalonia/editor.png) previews a supported subset of XAML with your own title and icon.

| Compact sidebar | Card library |
| :---: | :---: |
| ![The same home with more room for cards](assets/screenshots/avalonia/compact.png) | ![Built-in and community cards in a separate window](assets/screenshots/avalonia/cards.png) |

## Who’s playing tonight?

In **Social → Networks**, blue means online, green means in game and gray means offline. Pin a regular teammate, switch groups or pop the member list out into a separate window. Sign-in, game, invitation and message notifications can be turned off.

![Maple is playing Fabric 26.3 and taking requests to join](assets/screenshots/avalonia/network.png)

**Networks is in beta.** Join the same trusted Radmin LAN network, then exchange a JimmCL group invite privately. Only the selected group is active. Direct connections may expose your IP address. Using a Minecraft skin as your avatar shares your public player name with group members.

| Pinned teammates | Private conversation |
| :---: | :---: |
| <img src="assets/screenshots/avalonia/members.png" width="300" alt="Pinned, playing, online and offline members"> | <img src="assets/screenshots/avalonia/chat.png" width="300" alt="Private messages and delivery status"> |

- **Private messages** use end-to-end encryption. Press Enter to send while both players are online. The last 100 messages in each conversation are stored encrypted on this device, separately for each group. The last known avatar stays visible offline.
- **Joining a world** requires a compatible game and loader. The host must share the version, allow requests or direct joins and open the world to LAN. JimmCL detects the LAN port. The host can [review a request](assets/screenshots/avalonia/approval.png) in private chat.

## Bring your existing setup

- Search Modrinth, CurseForge and Builder (构筑者), manage local mods, install worlds and keep skins in the LittleSkin wardrobe. Horizon instances have their own mods. Lunar Client profiles can launch here too.
- [Terracotta](https://github.com/burningtnt/Terracotta) rooms and Java server management are still under **Social**. Lolia access uses your own account.
- Switch between [Original Blue and Star Blue](assets/screenshots/avalonia/theme.png). English, Simplified Chinese and Traditional Chinese are available. Preference imports leave the original files in place and exclude sign-in credentials.

Screenshots use sample players, messages and game data. Community cards depend on their providers. Windows updates use the EXE. If your copy looks for a Windows ZIP, download the new EXE once. On Mac, the arm64 (Apple silicon) and x64 (Intel) ZIPs contain JimmCL.app and the runtime. These builds are not notarized by Apple. All three platforms include built-in access to the CurseForge catalog. Radmin LAN remains Windows-only. Please remove invite codes and account details before reporting issues.

## Credits

Original author **龙腾猫跃** · [Support PCL](https://meloong.com/afd/a/LTCat) · Contributing developer **HerobrineXia**

Thanks to MeloongCore, Terracotta (Burning_TNT), EasyTier, BMCLAPI, MC 百科 and all contributors. Patrick’s PCL hexagon icon inspired the J logo. Original credits and [licenses](LICENCE) are preserved. Please report JimmCL issues in this repository.
