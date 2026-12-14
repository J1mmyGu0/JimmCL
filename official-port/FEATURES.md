# Jimm Craft Launcher 功能说明

JimmCL 1.0.0（PCL 2.99.1.1）以原版 PCL VB 源码为基础，面向个人使用习惯扩展功能。原版 Mod 管理器与既有启动 / 下载功能保留，不使用 CE Core 或 CE Mod 管理器。

## 功能

- 游戏启动、微软登录、Java 管理、版本隔离、Mod 管理，继续采用原版实现。
- 世界与服务端插件加入原版资源搜索 / 详情 / 保存框架；世界使用 CurseForge，插件支持 CurseForge / Modrinth。不会自动解压覆盖已有存档。
- 个性化界面提供简体 / 繁体 / English、独立区域格式、全局与 MOTD 字体、默认恢复，以及 Java 服务器状态预览。新增按钮、下拉框、输入框使用 PCL 原生控件。
- 独立 EasyTier 2.6.4 联机：创建 U/ 编号，兼容 CE 旧码及原版邀请码凭据，不访问 PCL 官方大厅或强制发现节点。所有下载、RPC 和连接等待在后台执行，支持取消、超时和断开，仅清理本会话拥有的进程。
- 产品名、图标、头像、作者资料和文件版本统一为 JimmCL。关于页注明 PCL 改版及原作者龙腾猫跃；项目开发者为叶满径。
- 项目更新使用自己的 GitHub 仓库 ID 1495679693，独立的 v1.0.0 语义版本不与基础 PCL 版本混比。

## 独立联机

先开放游戏局域网并填入端口创建大厅；朋友加入后，使用页面显示的 127.0.0.1:端口在 Minecraft 中直接连接。双方需要使用相同节点列表，联机页与设置页共享自定义节点设置。

默认社区节点：tcp://easytier.weiai.org.cn:11010、tcp://et.sumnight.top:11010、tcp://161.33.207.13:51010。来源：[社区节点监控](https://ruixuan.online/uptime/easytierv2/)、[运营者公告](https://github.com/orgs/EasyTier/discussions/2429)。可换成自己的 TCP / UDP 节点，不需要 Natayark 账号。

引擎下载来自 [EasyTier v2.6.4](https://github.com/EasyTier/EasyTier/releases/tag/v2.6.4)，校验固定 SHA-256 后缓存到 LocalAppData/PCLThemePort/EasyTier/2.6.4-x64，并按文件哈希验证缓存。内部缓存路径保留以兼容已有安装。无 TUN，不修改系统网卡、DNS 或防火墙；使用 Cloudflare / Google 公共 STUN 地址。

U/ 和基础 Scaffolding 协议依据 CE / Terracotta 公开线格式独立实现，不加载或复制 CE 运行库，也不宣称支持完整 Natayark 平台服务。

## 验证边界

覆盖新身份与版本、关于页作者 / 头像 / 图标、独立更新版本比较、无 DLL / 改名 / 旧 DLL 单文件场景、下载与 API、语言 / 字体恢复、MOTD 协议、在线资源元数据、引擎安装和真实 TCP 转发。

已验证的网络范围为同一电脑两个进程通过回环或外部公共节点发现、查询大厅端口及传输数据。未完成两台设备跨网络、真实 CE 客户端互通、完整游戏启动或长期真实窗口交互测试。英语部分长提示保留原文，公共节点可用性由运营者维护。

## 上游与构建

PCL 基线：827f9a387edb6b54df53ed1edc0c1e07504c7b93；MeloongCore：173423655abc57ca52591fee2f73083eea844e41。编译入口为 official-port/build.ps1，原版源码项目为 upstream/Plain Craft Launcher 2/PCL.ThemePort.vbproj。构建 SDK 为 .NET 10，程序运行时为 .NET Framework 4.8。

ServiceComposer 仅在本地保留固定原版 EXE 现有服务配置，不写入源码，不打印值。仓库和发布包不包含用户运行配置、登录数据、日志或游戏存档。历史 CE 研究目录与草稿不作为产品输入。

原作者龙腾猫跃，JimmCL 开发者叶满径。保留上游图标参考、依赖署名与全部原始许可。
