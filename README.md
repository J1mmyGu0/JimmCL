> 当前构建已回到原版 PCL 公开源码，保留原版主题与 Mod 管理器，扩展联机、语言、字体和世界/插件资源下载；不以 PCL CE 为基础。两版 CE 修复预览已撤回为草稿。构建与验证范围见 [原版源码功能扩展说明](official-port/FEATURES.md)。

# Plain Craft Launcher 主题修复+下载修复

用于保存主题移植源码的仓库。第三方基于 PCL 独立修改，原作者为龙腾猫跃。

- 原项目：[Meloong-Git/PCL](https://github.com/Meloong-Git/PCL)
- 支持原作者：https://meloong.com/afd/a/LTCat
- 上游基线：`827f9a387edb6b54df53ed1edc0c1e07504c7b93`（正式版 2.99.1.1）
- MeloongCore：`173423655abc57ca52591fee2f73083eea844e41`，源码已包含在仓库中


## 编译

需要 Windows、Git、.NET SDK 10，以及 NuGet 和 GitHub 的网络访问。

```powershell
.\bootstrap.ps1
```

脚本从固定上游提交恢复未纳入源码备份的官方 ZIP 构建输入，再调用 `official-port/build.ps1`。
补丁器会严格核对原始正式版 EXE 的 SHA-256；未知版本会停止处理。
输出目录为 `成品/PCL主题移植版-单文件/`，EXE 可以单独复制或改名，不再需要外部主题 DLL。

## 源码目录

- `official-port/Runtime/`：内嵌主题模块。
- `official-port/Bootstrap/`：注入到 EXE 的内存加载器。
- `official-port/Standalone.Tests/`：无外部 DLL、改名和残留旧 DLL 的单文件回归测试。
- `official-port/Patcher/`：对固定正式版应用主题和下载修改的补丁器。
- `official-port/Tests/`：不打开主窗口的页面与服务、下载引擎验证。
- `upstream/`：包含第一阶段 VB.NET 主题移植改动的完整源码快照，以及 MeloongCore 源码和编译依赖。
- `upstream/THEME-PORT.md`：公开源码构建方案说明；该方案单独使用时仍需自行配置服务凭据。


## 单文件与仓库维护

干净目录、改名 EXE 和残留旧 DLL 三个场景各通过 24 项检查，内嵌模块均从内存加载，不解压主题 DLL。页面与服务、下载回归仍通过。

仓库地址：https://github.com/J1mmyGu0/PCL2-Theme 。后续更新通过已连接 GitHub 接口完成，无需浏览器或 CLI 登录，约定见 AGENTS.md。
