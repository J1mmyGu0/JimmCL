# 原版源码功能扩展（theme.5）

主程序始终基于 Meloong-Git/PCL 的 Visual Basic 公开源码（827f9a387edb6b54df53ed1edc0c1e07504c7b93），通过 PCL.ThemePort.vbproj 编译。保留原版 Mod 管理器和 16 个主题（0–14、星空蓝 42），不加载 CE 启动器、Core 或 Mod 管理器。

## 本次修复

- 语言翻译不再写入 ComboBox.Text / Content。设置使用有稳定身份的 MyComboBoxItem，并忽略临时 SelectedIndex=-1；避免翻译触发重新选项、数组越界及页面无法再次进入。
- 新语言、区域和字体设置改用 PCL 的 MyComboBox / MyComboBoxItem，MOTD 输入和查询改用 MyTextBox / MyButton。
- 联机改为在原版源码内独立实现的 EasyTier 会话和页面，删除原版发现节点 ID、强制节点、meloong.com 配置回退及旧状态机。没有 Natayark 登录依赖，不调用 PCL 官方大厅。
- 默认创建 U/ 大厅编号；依据 CE/Terracotta 的公开线格式独立实现 Base34 校验和、Scaffolding 游戏端口查询、ping 和基础握手；兼容旧 CE Base32 码的加入。没有复用 CE 实现源码或运行库。也可读取原版 PCL 邀请码中的网络凭据与端口，但不会访问其中的官方发现节点，需双方使用相同的自定义节点。
- 新建、加入、引擎下载、RPC 等操作不阻塞 UI。提供取消、超时、复制和断开，进程清理仅针对本会话启动的进程。加入先等 DHCP 虚拟地址就绪，再查询端口和建立转发；直接使用页面提供的 127.0.0.1:端口连接 Minecraft。
- 节点字段与“设置 → 联机 → 自定义节点”共用 LinkCustomPeer；保留优先直连 / 低延迟选项。自定义节点不会再被强制加上官方节点，房主和加入者应填写相同列表。

## 节点与引擎

旧 public.easytier.top / public2.easytier.cn / uptime.easytier.cn 在本次实际检查中 DNS 解析失败。默认改用多个公共社区中继，仍允许填写自己的 TCP/UDP EasyTier 节点：

- tcp://easytier.weiai.org.cn:11010
- tcp://et.sumnight.top:11010
- tcp://161.33.207.13:51010

来源：[社区节点监控](https://ruixuan.online/uptime/easytierv2/)、[节点运营者公告](https://github.com/orgs/EasyTier/discussions/2429)。公共节点由第三方维护，可用性可能变化。STUN 使用 Cloudflare 和 Google 的公共地址，参见 [Cloudflare STUN 文档](https://developers.cloudflare.com/realtime/turn/)。支持中继，不强制 p2p-only。

引擎来自 [EasyTier v2.6.4](https://github.com/EasyTier/EasyTier/releases/tag/v2.6.4)，首次连接后台下载固定 Windows x64 包，SHA-256 校验后安装到 LocalAppData/PCLThemePort/EasyTier/2.6.4-x64；缓存按文件哈希复核。使用 no-tun，不改 Windows 网卡、DNS 或防火墙。EXE 仍可单独复制，无旁置主题 DLL；联机引擎是按需缓存，首次联机需要联网。

## 保留功能

- 简体 / 繁体 / English，独立区域格式；英文覆盖常用界面和新页面，部分长提示、动态消息与第三方内容保留原文。
- 全局和 MOTD 字体、默认恢复、Java 服务器状态文本预览；不翻译用户输入或服务器文本，保留 WPF 绑定。
- 原版资源下载框架中的世界（CurseForge）与服务端插件（CurseForge / Modrinth）搜索、版本、详情和保存；不自动覆盖存档。
- 原主题、动态配色、星空蓝纹理、微软登录与 CurseForge 原有服务配置、游戏版本下载、去除反馈 / 投票 / 赞助者入口、自有 GitHub 更新检查。

## 验证范围

- 干净目录、中文改名、残留旧 DLL：各 36 项单文件检查。
- 原有集成：26 项，包括设备授权接口、CurseForge 鉴权搜索、Mojang 版本列表与实际客户端下载及 SHA-1。
- 新功能：71 项，包括实际语言选择事件往返、临时空选项、保存英语后重建个性化页、原生控件模板、字体 / 输入 / 绑定恢复、MOTD 协议、U/ 与旧码、参数校验、世界 / 插件在线元数据、生产引擎下载与缓存复核。
- 使用产品中的实际会话类启动两个隐藏 EasyTier 进程：回环发现、Scaffolding 端口查询、真实游戏 TCP 字节往返、取消清理通过；通过外部公共节点发现双方并完成数据往返也通过。
- 上述联网测试是在同一台电脑的两个进程间进行，**未验证两台机器跨网络、实际 CE 客户端互通、完整 Minecraft 启动或长期真实窗口交互**。基础 Scaffolding 握手不等于完整 CE/Natayark 平台功能；不宣称这些已测。

## 构建与署名

Windows + .NET 10 SDK：运行 ./bootstrap.ps1，或准备好输入后运行 ./official-port/build.ps1。最终程序运行时仍是 .NET Framework 4.8，不依赖 CE 的 .NET 运行时。

ServiceComposer 在本地保留固定原版 EXE 中已有服务配置，不打印、上传或将配置值写入源码；原始输入 SHA-256 必须为 DC4590213F4F63D9A02B7DE64B1919B66C04BF4A402398FB5E005F3897C1CC5C。公开源码不包含服务凭据。

保留 PCL、MeloongCore、EasyTier 及依赖的原署名和许可。协议参考：[PCL CE](https://github.com/PCL-Community/PCL2-CE)、Terracotta 的 U/ / Scaffolding 协议；本项目是独立 VB 实现。旧 CE 修复预览 .1、.2 已撤回为私有草稿，仅保留研究历史，不作为产品输入。

