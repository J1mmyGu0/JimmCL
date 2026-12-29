<p align="center"><img src="assets/jimmcl-logo.png" width="104" alt="JimmCL"></p>

<h1 align="center">PCL-JimmCL</h1>

<p align="center"><a href="README.md">English</a> · <a href="README.zh-CN.md">简体中文</a> · <a href="README.zh-TW.md">繁體中文</a></p>

<p align="center"><strong>把自己想用的小功能塞进 PCL，慢慢改成顺手的样子喵</strong></p>
<p align="center"><a href="https://gitcode.com/J1mmyGu0/JimmCL/releases">GitCode 国内下载</a>　·　<a href="https://github.com/J1mmyGu0/JimmCL/releases/latest">GitHub 下载</a>　·　<a href="https://github.com/J1mmyGu0/JimmCL/issues">反馈问题</a></p>

JimmCL 是 **叶满径** 基于 **龙腾猫跃** 的 [Plain Craft Launcher](https://github.com/Meloong-Git/PCL) 独立维护的 Minecraft Java 版启动器。**2.0 已将桌面界面移植到 Avalonia**，在 Windows 上可以继续使用原来的游戏目录、存档和版本隔离设置。

想知道谁在玩、世界开了没？打开 **社交 → 网络** 就能看到大家正在玩的版本，还能把群聊放在独立窗口里喵

![JimmCL 星空蓝主题下的成员列表，正在玩 Fabric 26.3 的 Maple 右侧有申请加入按钮](assets/screenshots/avalonia/network.png)

> 图中是当前源码在 Windows 上渲染的界面。玩家、聊天、资源列表和服务器配置使用示例数据。**成员列表右侧的加入按钮、回车发送和新的上线判断仍在测试**，目前的正式版可能与截图不同喵

## 一起玩，从一个群聊开始

**小蓝盾负责连通电脑，JimmCL 负责群聊。** 大家先在 Radmin LAN 里加入同一个私有网络，再由一人在 JimmCL 创建群聊，取好群名，把群邀请码私发给其他人。已经有邀请码的朋友直接选「我有邀请码」就好喵

- **看谁在线**　蓝色表示在线，绿色表示正在玩游戏，灰色表示离线。测试版收到对方 JimmCL 的有效状态后才会点亮头像。只开小蓝盾不会触发上线提醒。
- **管理群聊**　可以创建多个群，在「我的群聊」里切换。每次只连接当前群，切换群聊不影响小蓝盾里的网络。右键成员可以置顶。昵称和头像只需设置一次，之后的修改会同步给在线成员。选择「自动使用正版头像」后，群成员会收到你的公开游戏名，用来查找皮肤。
- **私聊和群聊**　点头像私聊，或点「群聊」喊上大家。消息在成员之间端到端加密，只发给在线的人，退出启动器后清空。测试版按 Enter 发送，粘贴多行文字会合成一行。

| 独立成员列表 | 群聊 | 私聊与送达状态 |
| :---: | :---: | :---: |
| ![置顶成员、游戏中、在线和离线分组](assets/screenshots/avalonia/members.png) | ![树屋小队正在约定集合地点](assets/screenshots/avalonia/group.png) | ![和 Maple 确认游戏版本](assets/screenshots/avalonia/chat.png) |

好友上线、开始游戏、发来邀请或消息、进入你的世界时，屏幕右下角会弹出提醒。想安静玩一会儿，可以在「网络设置」里关掉桌面通知。

<p align="center"><img src="assets/screenshots/avalonia/online.png" width="332" alt="上线和开始游戏的桌面通知"> <img src="assets/screenshots/avalonia/message.png" width="332" alt="好友发来的消息预览"></p>

## 好友的世界，什么时候能进？

绿色只表示对方在玩。房主需要在「网络设置」里开启版本分享、允许加入，再在单人世界里按 Esc，选择「对局域网开放」。双方使用新版时，JimmCL 会自动识别这个世界的端口，通过小蓝盾连接。

| 房主选择加入权限 | 房主收到加入申请 |
| :---: | :---: |
| ![选择头像、分享游戏版本和请求后加入](assets/screenshots/avalonia/profile.png) | ![在私聊中同意或拒绝申请](assets/screenshots/avalonia/approval.png) |

选「请求后加入」，好友点击「申请加入」后要等房主同意。选「成员可直接加入」，好友点「加入游戏」即可。关闭世界或选择「不允许加入」，按钮就会消失。请事先安装匹配的游戏版本和加载器。加入权限只控制启动器内的邀请和加入流程，请只对信任的网络开放世界。

## 还有两种联机方式

| [陶瓦联机](https://github.com/burningtnt/Terracotta) | Java 服务器 |
| :---: | :---: |
| ![用房间码创建或加入陶瓦房间](assets/screenshots/avalonia/rooms.png) | ![选择 Paper、游戏版本和联机方式](assets/screenshots/avalonia/server.png) |

**社交 → 联机** 可以用房间码邀请好友一起玩单人存档。**社交 → 服务器** 可以创建和管理本机服务器、安装插件，也可以用自己的 Lolia 账号设置公网映射。

## 给下一次冒险做准备

| 三站 Mod 搜索 | 皮肤衣柜 |
| :---: | :---: |
| ![同一列表里的 Modrinth、CurseForge 和构筑者示例项目](assets/screenshots/avalonia/mods.png) | ![在衣柜里预览皮肤正反面](assets/screenshots/avalonia/wardrobe.png) |

- **资源与存档**　一起搜索 Modrinth、CurseForge 和构筑者，按游戏版本和加载器筛选。下载世界时选择目标实例，地图会装进对应的存档目录。
- **皮肤与披风**　逛逛 LittleSkin，把喜欢的皮肤放进衣柜。登录正版账号后，还能更换游戏皮肤和已拥有的披风。
- **其他客户端**　可以安装多份 Horizon 实例、管理各自的 Mod，也能读取和启动 Lunar Client 里建好的档案。Horizon 需要拥有游戏的微软账号。

## 带上旧存档，换个新界面

在「更多 → 数据迁移」里预览可导入的旧设置和媒体。只导入设置时，原目录会保留。移动游戏文件夹需要另外勾选，账号和登录令牌不会随迁。普通版和仅支持微软正版登录的 r 版分别更新。

| 启动页与版本选择 | 导入前预览 |
| :---: | :---: |
| ![在普通版中选择 Fabric 26.3](assets/screenshots/avalonia/home.png) | ![选择旧版目录，按需移动游戏文件夹](assets/screenshots/avalonia/migration.png) |

| 星空蓝和字体设置 | 更新来源与更新方式 |
| :---: | :---: |
| ![原版蓝、星空蓝和两套字体设置](assets/screenshots/avalonia/theme.png) | ![选择更新来源、查看更新日志](assets/screenshots/avalonia/updates.png) |

在[语言设置](assets/screenshots/avalonia/language.png)里可以选择简体中文、繁體中文或 English，区域格式可以单独设置。想换换口味，试试「原版蓝」，独立好友窗口也会跟着变色喵

更新可以选 GitHub、GitCode 或智能检测，想自己决定什么时候安装就选「自动检查，仅提醒我」。等下载的时候，还可以去[百宝箱](assets/screenshots/avalonia/tools.png)读读回声洞里的原版留言喵

社交功能仍处于 Beta 阶段。如果遇到问题，欢迎到 [Issues](https://github.com/J1mmyGu0/JimmCL/issues) 留下版本号和复现步骤。发截图前记得遮住邀请码和账号信息喵

## 感谢

原作者 **龙腾猫跃** · [支持 PCL](https://meloong.com/afd/a/LTCat) · 协力开发者 **HerobrineXia**

感谢 MeloongCore、Terracotta（Burning_TNT）、EasyTier、BMCLAPI、MC 百科和所有贡献者。J 图标参考了 Patrick 的 PCL 六边形图标。保留原始署名和[许可证](LICENCE)。JimmCL 由叶满径独立维护，遇到问题请在本仓库反馈喵
