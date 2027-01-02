<p align="center"><img src="assets/jimmcl-logo.png" width="104" alt="JimmCL"></p>

<h1 align="center">PCL-JimmCL</h1>

<p align="center"><a href="README.md">English</a> · <a href="README.zh-CN.md">简体中文</a> · <a href="README.zh-TW.md">繁體中文</a></p>

<p align="center"><strong>把自己想用的小功能塞进 PCL，慢慢改成顺手的样子喵</strong></p>
<p align="center"><a href="https://gitcode.com/J1mmyGu0/JimmCL/releases">GitCode 国内下载</a>　·　<a href="https://github.com/J1mmyGu0/JimmCL/releases/latest">GitHub 下载</a>　·　<a href="https://github.com/J1mmyGu0/JimmCL/issues">反馈问题</a></p>
<p align="center"><a href="https://jimmcl.yjlt.top/">官方网站</a> · QQ群 <strong>1135741043</strong></p>
<p align="center"><a href="LICENSE.md#简体中文版">JimmCL 源码许可 1.0</a> · <a href="docs/licenses/PCL-LICENSE">PCL 分发有限许可</a> · <a href="LICENSE.md">各组件用哪份许可？</a></p>

Jimm Craft Launcher (JimmCL) 是由 **叶满径** 独立维护的 Minecraft Java 版启动器，部分代码和资源来自 **龙腾猫跃** 开发的 [Plain Craft Launcher](https://github.com/Meloong-Git/PCL)。**2.0 已将桌面界面移植到 Avalonia**，可以继续使用原来的游戏目录、存档和版本隔离设置。

JimmCL 是非官方启动器，与 Mojang 和 Microsoft 无关联，也未获其认可。

**[v2.0.006](https://github.com/J1mmyGu0/JimmCL/releases/latest) · Windows x64（EXE，.NET 10）· macOS（Apple 芯片和 Intel）· Linux x64 和 ARM64**

## v2.0.006 更新了什么？

在**我的**里查看截图，在版本设置里管理存档。游戏崩溃时，启动器会给出简短分析。外置登录支持选择角色，拖进来的材质包会显示包内格式喵

构筑者已改用 [HTTPS](https://ddmine.qd.je/)。

<details>
<summary>Linux 应该下载哪个文件？</summary>

用 `uname -m` 看处理器架构，`x86_64` 选 **x64**，`aarch64` 选 **ARM64**，所有包都自带 .NET 10 喵

| 系统或使用方式 | 下载文件 |
|---|---|
| Ubuntu、Debian | `.deb` |
| Fedora 等兼容的 RPM 系统 | `.rpm` |
| Arch Linux、Arch Linux ARM | `.pkg.tar.zst` |
| 单文件运行 | `.AppImage`，先在文件属性里允许执行 |
| 便携版，支持应用内更新 | `.zip`，完整解压后运行 `./JimmCL` |

同名的 `.sha256` 文件用来校验下载。使用系统安装包或 AppImage 时，建议把更新设置为「仅通知」，有新版时安装新包或替换 AppImage 喵

</details>

[从 v1.3.007 到 v2.0.001，约朋友挖个矿少问了哪三句话？](docs/whats-new-v2.0.001.zh-CN.md)

<details>
<summary>Mac 提示“JimmCL 已损坏，无法打开”？查看修复命令</summary>

Mac 版尚未通过 Apple 公证。请先确认 ZIP 来自你信任的[项目发布页](https://github.com/J1mmyGu0/JimmCL/releases/latest)，且 SHA-256 与配套的 `.zip.sha256` 文件一致。解压后把 `JimmCL.app` 拖到「应用程序」，在「终端」里粘贴下面这行命令，按回车，再打开 JimmCL 喵

```sh
xattr -dr com.apple.quarantine "/Applications/JimmCL.app"
```

这条命令只移除 JimmCL 的下载隔离标记，无法修复真正损坏的文件。如果校验不一致，或系统提示含有恶意软件，请勿执行命令或打开应用。[查看 Apple 的安全说明](https://support.apple.com/zh-cn/102445)

</details>

![星空蓝主页，选中了 Fabric 26.3，放着下载入口和一张树屋施工备忘](assets/screenshots/avalonia/home.png)

## 把常用的留在手边

左栏收起来，启动、选版本和改设置还在。想一眼看到朋友在玩什么，就从独立的「添加卡片」窗口把「在线好友」拖进主页。新闻、更新日志和快捷入口都能随手排序、单独关掉。想留张备忘，还能在[自定义卡片编辑器](assets/screenshots/avalonia/editor.png)里选图标、写标题，用支持的 XAML 标签边写边预览喵

| 收起左栏的同一张主页 | 挑选卡片 |
| :---: | :---: |
| ![保留头像和启动按钮的紧凑侧栏](assets/screenshots/avalonia/compact.png) | ![独立窗口里的内置卡片和社区卡片](assets/screenshots/avalonia/cards.png) |

## 今晚谁在玩？

打开「社交 → 网络」，**绿色在游戏里，蓝色在线，灰色离线**。可以右键置顶常玩的朋友、切换群组，或者把成员列表单独放在屏幕旁边。上线、开玩、邀请和私信都有可关闭的桌面提醒喵

![Maple 正在玩 Fabric 26.3，右边可以申请加入](assets/screenshots/avalonia/network.png)

**网络功能仍在 Beta 阶段。** 先和朋友加入同一个可信的小蓝盾（Radmin LAN）网络，再私下分享 JimmCL 群组邀请码。一次只连接当前选中的群组。直连时对方可能看到你的公网 IP，启用正版头像会把公开的游戏名分享给群成员。

| 独立成员窗口 | 一对一私聊 |
| :---: | :---: |
| <img src="assets/screenshots/avalonia/members.png" width="300" alt="置顶、游戏中、在线和离线成员"> | <img src="assets/screenshots/avalonia/chat.png" width="300" alt="私聊内容和送达状态"> |

- **私聊**采用端到端加密。双方在线时按 Enter 发送。每个群组里的每段私聊在本机加密保留最近 100 条，重开还能看，朋友离线也会保留上次的头像。
- **一起玩**需要匹配的游戏版本和加载器。房主开启版本共享、允许加入，并在世界里选择「对局域网开放」后，启动器会自动识别端口。房主可以让成员直接加入，也可以在[私聊里逐个确认](assets/screenshots/avalonia/approval.png)。

## 原来的家当也带上

- 从 Modrinth、CurseForge 和构筑者找资源，管理本地 Mod、安装世界、收藏 LittleSkin 皮肤。Horizon 各实例的 Mod 分开管理，也能启动已有的 Lunar Client 配置。
- [陶瓦](https://github.com/burningtnt/Terracotta) 联机和 Java 服务器管理都在「社交」里。需要 Lolia 映射时使用自己的账号。
- [原版蓝和星空蓝](assets/screenshots/avalonia/theme.png)可以切换，支持简体中文、繁體中文和 English。导入偏好时会保留原文件，账号凭据不会随偏好导入。

截图使用示例玩家、对话和游戏资料。社区卡片的内容取决于来源网站。Windows 更新使用 EXE。若提示缺少 Windows ZIP，请从发布页手动换一次新版 EXE。Mac 的 arm64（Apple 芯片）和 x64（Intel）压缩包内含 JimmCL.app 和运行时，尚未通过 Apple 公证。三个平台都能直接搜索 CurseForge 资源。小蓝盾仍仅支持 Windows。反馈问题前记得遮住邀请码和账号信息喵

## 感谢

原作者 **龙腾猫跃** · [支持 PCL](https://meloong.com/afd/a/LTCat) · 协力开发者 **HerobrineXia**

感谢 MeloongCore、Terracotta（Burning_TNT）、EasyTier、BMCLAPI、MC 百科和所有贡献者。J 图标参考了 Patrick 的 PCL 六边形图标。[JimmCL 源码许可 1.0](LICENSE.md) 的适用范围和上游署名见[许可与第三方声明](LICENSING.md#简体中文)。JimmCL 由叶满径独立维护，遇到问题请在本仓库反馈喵
