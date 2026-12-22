<p align="center"><img src="assets/jimmcl-logo.png" width="104" alt="JimmCL"></p>

<h1 align="center">PCL-JimmCL</h1>

<p align="center"><a href="README.md">English</a> · <a href="README.zh-CN.md">简体中文</a> · <a href="README.zh-TW.md">繁體中文</a></p>

<p align="center"><strong>把自己想用的小功能塞进 PCL，慢慢改成顺手的样子喵</strong></p>
<p align="center"><a href="https://gitcode.com/J1mmyGu0/JimmCL/releases">GitCode 国内下载</a>　·　<a href="https://github.com/J1mmyGu0/JimmCL/releases/latest">GitHub 下载</a>　·　<a href="https://github.com/J1mmyGu0/JimmCL/issues">反馈问题</a></p>

JimmCL 是**叶满径**基于**龙腾猫跃**的 [Plain Craft Launcher](https://github.com/Meloong-Git/PCL) 独立维护的第三方改版，适用于 Windows 上的 Minecraft Java 版。

## 今晚想一起玩？

想把**单人存档**分享给好友？进游戏按 Esc，选择「对局域网开放」。回到 JimmCL 的「联机」页创建[陶瓦](https://github.com/burningtnt/Terracotta)房间，把房间码发给好友。收到邀请的小伙伴把整段消息粘进去就能加入，不用自己找出房间码喵

![陶瓦联机，粘贴邀请加入房间或开放自己的单人世界](assets/screenshots/rooms.png)

第一次联机会自动下载并校验陶瓦。联机时记得让启动器保持运行，进出游戏时它会照看好房间。旧版专用邀请码和手动节点设置已经停用。

## 想给小伙伴开个服？

到 **联机 → 服务器 → 新建服务器**，选好版本、端口和内存，读完并同意 Minecraft EULA 就可以开服了。JimmCL 会帮你准备服务端和 Java，支持原版、Fabric、Paper、Forge、NeoForge，也可以用自己能独立运行的 JAR。

| 新建服务器 | 用 Lolia 分享公网地址 |
| :---: | :---: |
| ![选择服务端核心、版本和联机方式](assets/screenshots/server.png) | ![使用服主自己的 Lolia 账号选择 TCP 隧道](assets/screenshots/lolia.png) |

- **发房间码**　开服后创建陶瓦房间，跟单人联机一样邀请好友。
- **发公网地址**　选择 [Lolia](https://lolia.link/) 映射，登录时设备码会自动复制。用自己的账号授权，选中指向服务器端口的 TCP 隧道并启动映射。流量算在服主自己的账号上，建议打开白名单。登录凭证在本机加密保存，可以随时退出登录。
- **管理自己的世界**　看控制台、发命令、打开服务器文件夹，停服后还能改人数、难度、游戏模式、PvP、白名单和服务器描述。归档的服务器会移到 `JimmCL/Servers/Archive`。

## 插件该放在哪个文件夹来着？

在 **资源 → 服务端插件** 选好文件，JimmCL 会列出兼容的服务器，优先选中你刚才管理的那台，或最近成功启动的兼容服务器。也可以另存为。

![插件管理页支持搜索、批量启用、禁用和删除](assets/screenshots/plugins.png)

Paper 和已有插件目录的自定义服务端都能用「插件管理」。可以搜索、从文件安装、下载新插件，或者一次选中好几个，批量启用、禁用、移到回收站。改动已有插件前记得先停服喵

## 右下角的小圆球也有新工作了

房间码忘了？点开任务球就能复制。服务器地址、Lolia 公网地址和下载任务也都在这里。连启动器自己的更新也能看进度、取消下载。

![任务球里的联机任务、复制地址和下载进度](assets/screenshots/tasks.png)

标题栏平时只露出小图标，鼠标移过去，名字就探出头来啦。藏掉几个入口，剩下的也会乖乖居中喵

![标题栏悬停动效](assets/screenshots/navigation.gif)

## 还有这些顺手的小功能

- **找资源**　可以一起搜索 CurseForge、Modrinth 和构筑者模组库，也能单独选来源。安装世界时会解压并找到真正的存档目录，再放进 `saves`。
- **换种玩法**　直接下载、启动用 Rust 编写的 Horizon，首次启动会准备所需游戏文件和运行环境。每个实例的存档与 Mod 独立保存，支持浏览和安装 Horizon 内容 Mod。也能下载官方 Lunar Client 安装程序，启动已保存的 Lunar 配置。
- **换身衣服**　搜索 LittleSkin、导入和重命名皮肤，转到衣柜看看正反面的立体预览，还能装备或卸下微软账号里的 Java 版披风。
- **按喜好调整**　简体中文、繁體中文和 English 随时切换，内置教程也有翻译。启动器和服务器 MOTD 可以分别选字体。
- **从 PCL 搬家**　到「更多 → 数据迁移」预览并导入偏好设置、背景、音乐和主页，导入后立即生效。需要搬游戏时，勾选对应选项就能把 `.minecraft` **移动**到 `JimmCL/Minecraft`。账号和登录凭证不会导入。
- **百宝箱与更新**　回声洞会逐字揭晓留言。清理游戏垃圾前可以先看清单。更新支持后台下载、退出后安装，更新前后都能看这版改了什么。

<details>
<summary>使用前的小提醒</summary>

Horizon 文件保存在 `.horizionminecraft`。连接在线验证服务器仍需登录 Horizon 账号，原生 Mod 仍需 Horizon 的构建工具。独立微软应用测试版已停止维护，正式版沿用 v1.0.18 的微软登录配置。

截图使用示例账号、服务器和插件。更多细节见[功能说明](official-port/FEATURES.md)。

</details>

## 感谢

原作者 **龙腾猫跃** · [支持 PCL](https://meloong.com/afd/a/LTCat) · 协力开发者 **HerobrineXia**

感谢 MeloongCore、Terracotta（Burning_TNT）、EasyTier、BMCLAPI、MC 百科和所有贡献者。J 图标参考了 Patrick 的 PCL 六边形图标。保留原始署名和[许可证](LICENCE)。JimmCL 由叶满径独立维护，遇到问题请在本仓库反馈喵
