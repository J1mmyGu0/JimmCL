<p align="center"><img src="assets/jimmcl-logo.png" width="128" alt="JimmCL"></p>

# Jimm Craft Launcher

**JimmCL · 让启动器更符合自己的使用习惯。**

JimmCL 是由 **叶满径** 开发的个人多功能 Minecraft 启动器，基于 **Plain Craft Launcher（PCL）原版公开源码**持续改进，保留熟悉的 PCL 界面与操作习惯。

稳定版仍为 **1.0.9**；**1.0.10 是独立微软应用接入预览版**，不会被稳定版自动更新安装。实测微软 / Xbox / XSTS 成功，Minecraft 服务返回 `403 Invalid app registration`，正版登录目前不可用。

源码开发版本：**1.0.10（PCL 2.99.1.1）**。完整翻译内置教程的目录与正文，外部文档按界面语言选择；只保留原版蓝和星空蓝，其他主题请使用 PCL 官方快照版。加入后台自动更新，保留 Export / Modify 修复及既有独立数据与原版启动下载实现。

[下载最新版本](https://github.com/J1mmyGu0/JimmCL/releases/latest) · [版本记录](https://github.com/J1mmyGu0/JimmCL/releases) · [功能与验证范围](official-port/FEATURES.md)

## 可以做什么

| 功能 | 说明 |
| --- | --- |
| 游戏启动与实例管理 | 保留原版 PCL 的登录、Java 管理、版本隔离与 Mod 管理器 |
| 游戏与资源下载 | Minecraft、加载器、模组、整合包、数据包、资源包、光影、世界和服务端插件 |
| 百宝箱 | 今日人品、内存优化、游戏垃圾清理、界面彩蛋、原版回声洞与自定义文件下载 |
| 独立联机 | EasyTier 创建与加入大厅，支持 U/ 编号和自定义节点，不依赖 PCL 官方大厅 |
| 个性化 | 保留 PCL 的外观选项，并提供全局字体、MOTD 字体、背景等设置 |
| 语言与区域 | 默认跟随系统，支持简体中文、繁体中文、English；可手动选择，区域格式独立 |
| 项目更新 | 从本仓库检查 JimmCL 的独立版本更新 |

项目以原版 PCL 源码为基础，不使用 PCL CE 的启动器、Core 或 Mod 管理器。新增界面沿用 PCL 原生控件。

## 下载和使用

从 [Releases](https://github.com/J1mmyGu0/JimmCL/releases/latest) 下载 `JimmCL-v1.0.9.exe`，放到希望使用的文件夹即可运行。EXE 可单独复制或改名，无需旁置功能 DLL；每个 Release 都提供 SHA-256 校验文件。

默认后台检查本仓库的稳定版 Release，下载并核对文件大小与 GitHub SHA-256，退出后原位替换 EXE，下次启动使用新版，无需浏览器下载。设置 → 其他 → 启动器更新 可改为仅提醒或关闭；关闭时仍可手动检查并下载安装。更新保留旧 EXE 备份，不变更账号、设置或游戏数据。

运行环境为 Windows 和 .NET Framework 4.8。独立联机目前验证的引擎平台是 Windows x64，首次联机会在后台下载并校验 EasyTier。

JimmCL 使用 EXE 旁的 `JimmCL/`、`%AppData%/JimmCL`、`%LocalAppData%/JimmCL`、临时目录 `JimmCL/` 和独立注册表 `HKCU/Software/JimmCL`。实例管理配置放在各实例的 `JimmCL/` 中。默认新游戏目录为 `JimmCL/Minecraft/`，不与原 PCL 共用账号缓存或互斥锁。自定义缓存路径也会增加 JimmCL 子目录。

在“更多 → 数据迁移”选择原来的 `PCL` 文件夹，可以预览并复制外观设置、背景、音乐、自定义主页和标题图片；已有设置与文件优先，原数据保留。旧 JimmCL 的外观配置可在首次启动时迁移。账号、登录令牌、密码和启动命令不迁移，升级后需要在 JimmCL 重新登录一次。已有游戏请在“版本选择”中添加其文件夹；主动选择同一游戏目录时，游戏本身的 Mod、存档和 options.txt 仍由 Minecraft 共用，启动器自身配置独立。首次读取旧实例时会将非凭据的实例管理设置复制到其 `JimmCL/` 子目录，之后两边独立保存。

### 首次启动与整合包导出

首次启动显示 JimmCL 使用条款，并提供原 PCL 协议入口；明确由叶满径独立维护、非官方发行版，PCL 原作者不参与本改版支持。同意后继续，拒绝或关闭不保存同意记录；以后不重复提示同一版条款。确认记录只在本机保存，不随导出包分发。可在关于页重新查看[本项目条款](JIMMCL-TERMS.md)。

导出选择“JimmCL 启动器程序”时，所有构建类型都打包当前 EXE，文件名固定为 `JimmCL.exe`，同时附带条款和原有许可，不会另行下载原版 PCL。全新配置默认星空蓝（42）和系统语言；已有手动选择或导入的配置优先。系统简体、繁体对应中文界面，其他语言使用英文。错误反馈和旧上游 Issue/PR 地址统一进入 [JimmCL Issues](https://github.com/J1mmyGu0/JimmCL/issues)，程序不自动创建报告。

### 联机

1. 房主在 Minecraft 中选择“对局域网开放”，将游戏显示的端口填入 JimmCL 并创建大厅。
2. 将 U/ 大厅编号发送给朋友。
3. 朋友加入后，在 Minecraft 多人游戏中直接连接 JimmCL 页面显示的 `127.0.0.1:端口`。

双方需使用相同的 EasyTier 节点设置。支持多个社区节点，也可在联机页或设置页填写自己的 TCP/UDP 节点；不需要 Natayark 账号。引擎运行于无 TUN 模式，不改系统网卡、DNS 或防火墙规则。

## 开发和构建

需要 Windows、Git、.NET SDK 10，以及 NuGet / GitHub 网络访问：

```powershell
.\bootstrap.ps1
# 输入已就绪时也可直接构建：
.\official-port\build.ps1
```

输出：`成品/JimmCL/JimmCL.exe`。

- `upstream/`：原版 PCL、MeloongCore 和必要的源码构建依赖。
- `official-port/`：构建、内嵌模块、服务配置组合与后台验证工具。
- `assets/`：项目图标。
- [构建说明](official-port/README.md)：构建步骤、兼容边界和验证命令。

构建 SDK 与运行时不同：生成的程序仍使用 .NET Framework 4.8。仓库不保存用户账号、登录令牌、游戏、日志或运行配置；第三方库中的上游构建依赖保留。内部程序集身份为兼容资源引用而保留，不代表产品名称。

## 验证与当前限制

已覆盖单文件启动、中文改名、旧 DLL 残留、版本检查、页面与资源元数据、语言往返、字体恢复、MOTD、引擎安装和真实 EasyTier 数据转发。具体结果随每次 Release 更新。

英文覆盖页面、筛选、提示、动态状态和内置帮助正文；主题仅有原版蓝和星空蓝两项。实例名、玩家名、原作者署名及用户自定义内容保留原文。外部教程有对应英文文档时按语言跳转，无英文源时提供本地英文说明并标明中文原始来源。联机已验证同一台电脑的两个独立进程通过回环和外部公共节点通信；尚未完成两台电脑跨网络、真实 CE 客户端互通或完整游戏启动实测。公共节点由第三方维护，可自行更换节点。

## 作者和致谢

- **叶满径**：Jimm Craft Launcher 的开发者。
- **龙腾猫跃**：PCL 原作者。[原项目](https://github.com/Meloong-Git/PCL) · [支持原作者](https://meloong.com/afd/a/LTCat)。
- **HerobrineXia**：PCL 协力开发者。
- 感谢 MeloongCore、EasyTier、BMCLAPI、MC 百科及其他上游依赖和贡献者。
- JimmCL 的 J 图标参考了 Patrick 制作的 PCL 六边形图标形式，并使用开发者头像的蓝紫色重新设计。

JimmCL 是独立维护的 PCL 改版，不是 PCL 官方发行版。保留 PCL 与各依赖的原始署名、版权和许可，详见 [LICENCE](LICENCE) 及各组件说明。


