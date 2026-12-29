<p align="center"><img src="assets/jimmcl-logo.png" width="104" alt="JimmCL"></p>

<h1 align="center">PCL-JimmCL</h1>

<p align="center"><a href="README.md">English</a> · <a href="README.zh-CN.md">简体中文</a> · <a href="README.zh-TW.md">繁體中文</a></p>

<p align="center"><strong>把自己想用的小功能塞进 PCL，慢慢改成顺手的样子喵</strong></p>
<p align="center"><a href="https://gitcode.com/J1mmyGu0/JimmCL/releases">GitCode 国内下载</a>　·　<a href="https://github.com/J1mmyGu0/JimmCL/releases/latest">GitHub 下载</a>　·　<a href="https://github.com/J1mmyGu0/JimmCL/issues">反馈问题</a></p>

JimmCL 是 **叶满径** 基于 **龙腾猫跃**的 [Plain Craft Launcher](https://github.com/Meloong-Git/PCL) 独立维护的第三方改版，适用于 Windows 上的 Minecraft Java 版。

**从 PCL 过来，先试哪一个？** 想开荒，先挑一张地图。想捏个新造型，去衣柜转一圈。想跟朋友一起玩，单人存档也能开房间喵

[客户端](#clients) · [资源与世界](#resources) · [皮肤与披风](#skins) · [联机](#rooms) · [开服与插件](#servers) · [数据迁移](#move) · [界面与语言](#look) · [百宝箱](#tools) · [软件更新](#updates)

![「圣诞夜」的标题栏飘起了雪。悬停时 JimmCL 向右滑动，展开为 PCL-JimmCL。指针继续向右，依次展开启动、资源、联机、设置和更多。](assets/screenshots/title-snow-1.3.001.gif)

### 和原版 PCL 相比

这里对照的是 JimmCL 使用的 [PCL 2.99.1.1 公开源码](https://github.com/Meloong-Git/PCL/tree/827f9a387edb6b54df53ed1edc0c1e07504c7b93)。Java 版启动、微软登录、Java 管理、版本隔离、普通 Mod 管理和整合包导出沿用 PCL。下表列出 JimmCL 在这些基础上增加或改过的部分。

| 想做什么 | JimmCL 多了什么 |
| --- | --- |
| 换个客户端 | Horizon 下载、多实例、专用 Mod 管理，以及 Lunar 档案启动和 Mod 管理 |
| 找资源 | 构筑者与另外两站一起搜，世界直接安装，插件按服务器选，LittleSkin 皮肤可存进衣柜 |
| 和朋友玩 | 陶瓦房间、本机 Java 服务器、Lolia 公网映射，右下角随时复制地址 |
| 带走自己的设置 | 数据独立保存，原 PCL 配置可预览导入，游戏目录可以选择直接移动 |
| 调整界面 | 三种界面语言、独立区域格式、双字体、服务器 MOTD 预览和动态导航 |
| 日常使用 | 补回公开源码中缺少的百宝箱功能，提供独立更新、备份和整合包分发支持 |

> 以下是 JimmCL 在 Windows 上实际运行的界面。三站搜索、世界列表、Horizon 目录、联机和服务器演示使用示例数据。图中的项目、地址和下载量仅作演示，点图可以看大图喵

<a name="clients"></a>

## 同一个版本，想玩两种存档？

**资源 → Horizon** 可以浏览 Windows x64 的每夜构建。选一个下载，再到「启动 → 版本选择」里找到它。第一次启动会补齐缺少的 Minecraft 游戏文件、支持库、资源和 Java 25，准备进度可以查看或取消。Horizon 本身是用 Rust 写的客户端。

| Horizon 实例概览与文件夹快捷入口 | Lunar Client 安装状态与官网下载入口 |
| :---: | :---: |
| ![Horizon 实例概览与文件夹快捷入口](assets/screenshots/horizon.png) | ![Lunar Client 安装状态与官网下载入口](assets/screenshots/lunar.png) |

- **再装一份**　同一构建可以重复安装。一份生存、一份测试 Mod，各有各的存档和 Mod，共用已准备好的资源。可以改名、收藏、打开版本或游戏目录。删除版本时保留存档和 Mod，最后一个同构建实例删除后才清理共享资源。
- **给 Horizon 装 Mod**　在「资源 → Horizon Mod」按名字、分类筛选，翻页、看详情、选版本安装。到实例的「Mod 管理」里多选启用、禁用或删除。下图演示搜索 `Zoom` 再重置条件。
- **启动前留意**　文件放在 `.horizionminecraft`。Horizon 仅支持使用拥有 Minecraft 的微软账号正版登录。内容 Mod 可以直接安装，原生 Mod 只能浏览和查看版本，安装要用 Horizon Launcher 的 Rust 工具链。

![在 Horizon Mod 的示例目录中筛出 Zoom 再恢复完整列表](assets/screenshots/search.gif)

**资源 → Lunar** 可以下载并打开官方安装程序、刷新安装状态。在 Lunar Client 中建好档案，回到 JimmCL 的版本选择页就能读取、选择和启动。概览里可以看官方版本说明，Mod 管理沿用熟悉的列表，下载 Mod 时能定位到该档案的目录。没有目录时先在 Lunar 里启动一次。页面也提供第三方工具 NoMoreLunarPlus 的项目入口，修改 Lunar 会使其原签名失效。

<a name="resources"></a>

## 地图下载好了，怎么进游戏？

| 「全部」里按同一列表展示三个 Mod 来源 | 搜索 CurseForge 世界并选择游戏版本安装 |
| :---: | :---: |
| ![「全部」里按同一列表展示三个 Mod 来源](assets/screenshots/mods.png) | ![搜索 CurseForge 世界并选择游戏版本安装](assets/screenshots/world.png) |

**找 Mod**　「资源 → Mod」的「全部」会一起搜 CurseForge、Modrinth 和构筑者。也可以单选来源，按名称、版本、加载器和类型筛选。构筑者用同一套项目详情、版本分组和下载列表，重新打开详情会刷新版本。正式版已配好这个只读源。

**装世界**　到「资源 → 世界」找到地图，打开详情，选文件再选目标游戏版本。JimmCL 下载到临时目录，解压后按 `level.dat` 找到真正的世界文件夹，放入该版本的 `saves`。打开游戏的「单人游戏」就能找到了喵

拿上图的「灯塔群岛」和「雪原车站」举个例子。一个 ZIP 里可以有多张地图，外面多套一层文件夹也没关系。重复安装会给新文件夹加序号，原存档留在原地。

```text
collection/灯塔群岛/level.dat  →  saves/灯塔群岛/level.dat
collection/雪原车站/level.dat  →  saves/雪原车站/level.dat
再次安装灯塔群岛                →  saves/灯塔群岛 (2)/level.dat
```

<a name="skins"></a>

## 下载了好多皮肤，今天穿哪件？

| LittleSkin 搜索结果与正反面预览 | 衣柜里的立体预览、重命名和更换皮肤 |
| :---: | :---: |
| ![LittleSkin 搜索结果与正反面预览](assets/screenshots/skin.png) | ![衣柜里的立体预览、重命名和更换皮肤](assets/screenshots/wardrobe.png) |

1. **资源 → 皮肤**　按名字搜索 LittleSkin，按收藏或时间排序。点进详情能看作者、模型和原站，也可以下载 PNG、添加到衣柜或直接应用。
2. **启动 → 正版账号 → 衣柜**　导入本地皮肤，切换 Steve 粗手臂或 Alex 细手臂，查看正反面、重命名、打开所在目录。换肤前会备份当前皮肤，原本用默认皮肤的也会记下来。
3. **衣柜 → 披风**　登录对应的微软账号，刷新并预览已有的 Java 版披风，挑一件装备，或者取下来。换肤和披风会改动该账号的游戏外观。

<a name="rooms"></a>

## 单人世界还能临时加个座位吗？

想把**单人存档**分享给好友？进游戏按 Esc，选择「对局域网开放」。回到 JimmCL 的「联机」页创建[陶瓦](https://github.com/burningtnt/Terracotta)房间，把房间码发给好友。收到邀请的小伙伴把整段消息粘进去就能加入，不用自己找出房间码喵

![陶瓦联机，粘贴邀请加入房间或开放自己的单人世界](assets/screenshots/rooms.png)

第一次联机会自动下载并校验陶瓦。联机时记得让启动器保持运行，进出游戏时它会照看好房间。旧版专用邀请码和手动节点设置已经停用。

可以设置联机昵称、查看房间成员。加入后到游戏的「多人游戏」选择局域网世界，或者复制地址直接连接。房主可以关闭房间，成员可以单独退出。

<a name="servers"></a>

## 想让大家进同一台服务器？

### 选择服务端和连接方式

到 **联机 → 服务器 → 新建服务器**，选好版本、端口和内存，读完并同意 Minecraft EULA 就可以开服了。JimmCL 会帮你准备服务端和 Java，支持原版、Fabric、Paper、Forge、NeoForge，也可以用自己能独立运行的 JAR。

| 新建服务器 | 用 Lolia 分享公网地址 |
| :---: | :---: |
| ![选择服务端核心、版本和联机方式](assets/screenshots/server.png) | ![使用服主自己的 Lolia 账号选择 TCP 隧道](assets/screenshots/lolia.png) |

- **发房间码**　开服后创建陶瓦房间，跟单人联机一样邀请好友。
- **发公网地址**　选择 [Lolia](https://lolia.link/) 映射，登录时设备码会自动复制。用自己的账号授权，选中指向服务器端口的 TCP 隧道并启动映射。流量算在服主自己的账号上，建议打开白名单。登录凭证在本机加密保存，可以随时退出登录。
- **管理自己的世界**　看控制台、发命令、打开服务器文件夹，停服后还能改人数、难度、游戏模式、PvP、白名单和服务器描述。归档的服务器会移到 `JimmCL/Servers/Archive`。

服务端默认开启正版验证。控制台能看启动日志，也能输入指令。服务器、存档和 Mod 目录都能从管理页打开。要换核心或版本时，请另建一台服务器。

### 插件该放在哪个文件夹来着？

在 **资源 → 服务端插件** 选好文件，JimmCL 会列出兼容的服务器，优先选中你刚才管理的那台，或最近成功启动的兼容服务器。也可以另存为。

![插件管理页支持搜索、批量启用、禁用和删除](assets/screenshots/plugins.png)

Paper 和已有插件目录的自定义服务端都能用「插件管理」。可以搜索、从文件安装、下载新插件，或者一次选中好几个，批量启用、禁用、移到回收站。改动已有插件前记得先停服喵

插件可以从 CurseForge 和 Modrinth 获取。比如刚在管理 Paper 服，点「下载新插件」，下载时就能选回这台服。装好后再到管理页检查哪些插件已启用。

### 切到别的页面，联机状态去哪看？

房间码忘了？点开任务球就能复制。服务器地址、Lolia 公网地址和下载任务也都在这里。连启动器自己的更新也能看进度、取消下载。

![任务球里的联机任务、复制地址和下载进度](assets/screenshots/tasks.png)

<a name="move"></a>

## 想先试试，原来的 PCL 怎么办？

JimmCL 的设置、缓存、登录信息和实例配置独立保存。两边如果选了同一个游戏目录，里面的 Mod 和存档仍然共用。

![更多里的数据迁移，先预览，再决定是否移动游戏目录](assets/screenshots/migration.png)

- **只带走习惯**　打开「更多 → 数据迁移」，选择原来的 `PCL` 文件夹，先点「预览迁移」。支持偏好、游戏目录路径、背景、音乐、主页、标题图片和自定义提示。已有设置和同名文件优先保留，账号和令牌不会导入。导入后立即刷新。
- **游戏也一起搬**　关掉游戏、其他启动器和下载任务，勾选移动选项再确认。它会把同盘的 `.minecraft` **直接移到** `JimmCL/Minecraft`，原路径不再保留一份。跨盘或目标已有游戏数据会跳过移动，保留原目录。
- **分发整合包**　导出时如果选择附带启动器，包里会带上当前的 `JimmCL.exe`、使用条款和第三方声明。接收方自己确认条款。想导出 `.mrpack` 时请取消勾选启动器。

<a name="look"></a>

## 想用英文界面，日期还按自己的习惯显示？

| 界面语言和区域格式分别选择 | 「原版蓝」和「圣诞夜」主题与两套字体预览 |
| :---: | :---: |
| ![界面语言和区域格式分别选择](assets/screenshots/language.png) | ![「原版蓝」和「圣诞夜」主题与两套字体预览](assets/screenshots/fonts-christmas-eve.png) |

- **设置 → 语言**　跟随系统，或选简体中文、繁體中文、English。区域格式另选中国大陆、台湾、美国或英国。内置帮助和教程也有翻译，自己的实例名不会跟着变。
- **设置 → 个性化**　全局字体和服务器 MOTD 字体可以分开设，也能恢复默认。填入 Java 服务器地址，点「读取服务器 MOTD」就能预览。新配置默认使用「圣诞夜」，也可以在这里换回「原版蓝」。
- **标题栏**　用「圣诞夜」时，图标背后会飘起小雪，近处落得快，远处落得慢。关掉动画，雪点就会静止喵　鼠标移到左上角的 JimmCL 上，标志会向右滑动，展开为 **PCL-JimmCL**。五个入口平时只显示图标，悬停展开名称，隐藏部分入口后剩下的仍居中。进入服务器管理等子页，标题栏会让出位置给返回箭头和页面名称。启动时太长的版本名、步骤和速度会自动显示省略号。

<a name="tools"></a>

## 这里有个按钮叫「千万别点」

**更多 → 百宝箱** 里的回声洞收录了 735 条原版留言。点一下，看它慢慢把话说完喵

![在百宝箱点击回声洞，逐字显示下一条原版留言](assets/screenshots/echo.gif)

- **今日人品、千万别点**　前者每台电脑每天固定一个分数，后者嘛……按 Esc、再点一次或等几秒就能恢复。
- **内存优化、清理游戏垃圾**　内存整理效果因系统而异。清理时先列出日志、崩溃报告、调试文件和过期临时下载，确认后移到回收站。不会清理存档、Mod、配置和截图。
- **下载自定义文件**　粘贴 HTTP 或 HTTPS 链接，识别文件名、选目录，交给多线程下载任务处理。能看进度、取消和打开文件夹。
- **启动提示**　保留「你知道吗」，还可以把自己的句子放进 `JimmCL/hints.txt`。

<a name="updates"></a>

## 想知道这次更新了什么？

![独立软件更新页，选择来源、更新方式或查看更新日志](assets/screenshots/updates.png)

到 **设置 → 软件更新** 选择智能检测、GitHub 或 GitCode。可以后台下载、退出后安装，也能只提醒或关掉自动检查。随时可以手动检查、查看更新日志。下载后会核对文件大小和 SHA-256，并保留旧版备份。更新前后都能看到改了什么。更新器会把 v1.3.001 识别为 v1.3.0 之后、v1.3.1 之前的修订版。

独立微软应用测试版已停止维护，正式版沿用 v1.0.18 的微软登录配置。更多细节见[功能说明](https://github.com/J1mmyGu0/JimmCL/blob/jimmcl-legacy/official-port/FEATURES.md)。

## 感谢

原作者 **龙腾猫跃** · [支持 PCL](https://meloong.com/afd/a/LTCat) · 协力开发者 **HerobrineXia**

感谢 MeloongCore、Terracotta（Burning_TNT）、EasyTier、BMCLAPI、MC 百科和所有贡献者。J 图标参考了 Patrick 的 PCL 六边形图标。保留原始署名和[许可证](LICENCE)。JimmCL 由叶满径独立维护，遇到问题请在本仓库反馈喵
