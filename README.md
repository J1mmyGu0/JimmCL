# Plain Craft Launcher (PCL) 主题移植版

用于本人保存源码的私有仓库。第三方基于 PCL 独立修改，原作者为龙腾猫跃。

- 原项目：[Meloong-Git/PCL](https://github.com/Meloong-Git/PCL)
- 支持原作者：https://meloong.com/afd/a/LTCat
- 上游基线：`827f9a387edb6b54df53ed1edc0c1e07504c7b93`（正式版 2.99.1.1）
- MeloongCore：`173423655abc57ca52591fee2f73083eea844e41`，源码已包含在仓库中

## 当前实现

推荐使用 v2：以固定版本的完整正式版程序为基础，连接独立主题模块，保留原程序的微软登录和 CurseForge 配置，恢复游戏下载入口。

- 15 个主题、标题栏纹理、动态变色、自定义配色和设置保存。
- 恢复原版游戏、版本组件修改与整合包相关的下载入口。
- 没有自制版启动说明弹窗。
- 保留正常的账号授权、正版购买检查及 TLS 验证。
- 独立注册表与单实例锁，不覆盖原官方程序。

## 编译

需要 Windows、Git、.NET SDK 10，以及 NuGet 和 GitHub 的网络访问。

```powershell
.\bootstrap.ps1
```

脚本从固定上游提交恢复未纳入源码备份的官方 ZIP 构建输入，再调用 `official-port/build.ps1`。
补丁器会严格核对原始正式版 EXE 的 SHA-256；未知版本会停止处理。
输出目录为 `成品/PCL主题移植版-v2/`，运行时须同时保留 EXE 与 `ThemePort.Runtime.dll`。

## 源码目录

- `official-port/Runtime/`：v2 主题模块。
- `official-port/Patcher/`：对固定正式版应用主题和下载修改的补丁器。
- `official-port/Tests/`：不打开主窗口的页面与服务、下载引擎验证。
- `upstream/`：包含第一阶段 VB.NET 主题移植改动的完整源码快照，以及 MeloongCore 源码和编译依赖。
- `upstream/THEME-PORT.md`：公开源码构建方案说明；该方案单独使用时仍需自行配置服务凭据。

## 已验证与范围

v2 页面检查 20 项通过，综合检查 26 项通过，覆盖主题、微软设备授权接口、CurseForge 鉴权搜索、版本列表和 Minecraft 客户端文件下载及 Mojang SHA-1 校验。
没有替用户完成微软账号登录，也没有启动游戏；文件下载校验不等同于完成全部版本依赖安装。

本仓库不包含用户登录令牌、浏览器会话、私有配置、运行日志、下载的游戏文件、编译后的成品或内置官方服务配置的正式版二进制文件。
保留原有 LICENCE 与第三方许可；这个源码存档不表示取得公开分发修改版的授权，也不代表官方发布。
