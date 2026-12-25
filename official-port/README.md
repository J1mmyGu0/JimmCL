# JimmCL 构建与验证

产品为 JimmCL 1.3.007b，基础版本 PCL 2.99.1.1。该合规审查分支基于 v1.3.007 正式版，禁止离线启动；主程序从原版 VB 源码编译，不以 CE 作为产品基础。

版本号第三段以 0 开头时按修订号排序，例如 `1.3.0 < 1.3.001 < 1.3.002 < 1.3.003 < 1.3.004 < 1.3.005 < 1.3.006 < 1.3.007 < 1.3.1`。标签、产品版本和下载文件名保留前导零，Windows 文件版本用四段数字（`1.3.007` 对应 `1.3.0.7`）。`1.3.007b` 是单小写后缀的审查分支版本：安装版本与 `1.3.007` 同序，带后缀的标签永远不会成为更新候选，也不会提示 `1.3.007` 或自身为更新；它仍能识别后续数字正式版本。发布前还需按正式版本流程同步 release-source.json 与发布标签校验。

## 构建

在 Windows 使用 .NET SDK 10：

```powershell
.\bootstrap.ps1
# 或输入已齐备后：
.\official-port\build.ps1
```

输出到 `成品/JimmCL/JimmCL.exe`，运行时为 .NET Framework 4.8，可单独复制或改名。

流程：编译上游依赖和 PCL 源码；ServiceComposer 在本地保留固定原版输入已有的微软 / CurseForge 服务配置；封装所需模块和资源。原始输入 SHA-256 必须为 DC4590213F4F63D9A02B7DE64B1919B66C04BF4A402398FB5E005F3897C1CC5C。配置值不会打印或写入源码。用户运行设置、账号、令牌和日志不进入仓库。

产品身份定义位于 `upstream/Plain Craft Launcher 2/Modules/JimmBranding.vb`，更新版本还需同步文件版本、内嵌更新标签和 `release-source.json`；回归检查覆盖这些位置是否一致。保留内部程序集身份和资源 URI；从 1.0.2 起，注册表、加密域、AppData、临时缓存、实例管理目录与互斥锁使用 JimmCL 独立身份。迁移不复制登录令牌。

## 隔离构建环境

`bootstrap.ps1` 只从固定的上游提交下载 `最新正式版.zip` 和 `Help.zip`，并先校验各自的 SHA-256；已存在的输入校验不符会直接失败。`official-port/audit-dependencies.ps1` 使用 `dotnet list package --vulnerable --include-transitive` 检查全部 14 个项目。

不想改动系统安装时，可把 .NET SDK 10.0.100 的 Windows x64 zip 解压到 `tools/dotnet-sdk-10.0.100`（SHA-512 `24B033418A3969EFFD49B4651EF7EBBFFEB284773B99545D78DCE61A82E57F38DB7FACDB013C609BA15573C072F0E093363AE470824A6847F3C6111078C1FB64`），设置 `NUGET_PACKAGES=tools\nuget-packages` 复用本地 NuGet 缓存，并把 `tools\dotnet-sdk-10.0.100\dotnet.exe` 作为 `-Dotnet` 传入脚本或临时加入 PATH。根目录 `NuGet.config` 只启用 nuget.org；`tools/` 不进入版本库。

## 持续集成

`.github/workflows/ci.yml` 在推送和拉取请求时运行：

- 工作流、密钥与发布脚本检查：actionlint、zizmor、gitleaks（工作区与完整 Git 历史，历史误报基线见 `.gitleaksignore`）、镜像发布脚本单元测试。
- Windows 构建与回归：bootstrap、依赖漏洞审核、Features.Tests、Standalone.Tests 的干净 / 改名 / 旧 sidecar 情形、Skins.Tests。

`Build and publish JimmCL` 在同一工作流内拆分权限：构建作业只读并要求通过测试与依赖审核，构建产物上传后由发布作业再次核对 SHA-256；发布作业具有发布与证明所需的最小权限；GitCode 镜像在发布完成后由单独作业执行，不再监听 `workflow_run`。第三方 action 固定到提交 SHA，检出时不保留凭据。旧的 `publish-release.yml`、`publish-ce-release.yml` 及对应清单保留在仓库中供历史参考，不参与当前发布流程；发布新版本请使用 `build-publish.yml` 与 `release-source.json`。

## 验证

JimmCL 已在 Lolia 登记为公开桌面应用。LoliaAccount.vb 内置公开的 Client ID，使用[设备授权](https://docs.lolia.link/developers/oauth)。服主在官网登录自己的账号。构建无需客户端密钥或个人令牌，独立发行的衍生项目应使用自己登记的公开应用。

运行 dotnet run --project official-port/Lolia.Tests/AccountTests -c Release 验证模拟设备登录、轮询、权限和隧道筛选。运行 dotnet run --project official-port/Lolia.Tests/WorkerTests -c Release -- --verify 验证官方组件及本机模拟配置。后者会下载经过校验的 frpc 并执行配置检查。两项测试均不会使用真实账号或建立公网映射。

```powershell
dotnet build official-port/Standalone.Tests -c Release
official-port/Standalone.Tests/bin/Release/net48/Standalone.Tests.exe 成品/JimmCL/JimmCL.exe

./official-port/Features.Tests/Prepare-Fixtures.ps1
dotnet build official-port/Features.Tests -c Release
official-port/Features.Tests/bin/Release/net48/Features.Tests.exe 成品/JimmCL/JimmCL.exe --network

dotnet build official-port/Tests -c Release
official-port/Tests/bin/Release/net48/Tests.exe
```

另行在无 DLL 的改名目录和含旧 DLL 的目录运行 Standalone.Tests（旧 DLL 情形加 `--stale-sidecar`）。联机测试见 Terracotta.Tests（--pair 会使用真实组件联网），服务器测试见 Server.Tests/Smoke.ps1（需 JDK，仅运行本机模拟进程）。`--preview` 在后台渲染关于页，不打开启动器窗口。

测试不登录用户账号，不修改游戏实例和存档。单机双进程传输不等于两台设备跨公网实测。

### Mod 资源回归检查

- 在中英文界面打开有多个游戏版本的 Mod，检查「全部」和单个版本下的可见文件列表、展开和下载入口。切换筛选、滚动、返回再进入后都应能正常操作。
- 使用隔离测试实例检查自动识别与更新检测，确认无需手动刷新即可显示结果。验证时同时检查可见内容和交互，不能只统计已加载的条目数。

## 资源与署名

作者头像由叶满径提供，J 图标使用头像的蓝紫配色并参考 PCL 原图标形式。Images/Branding 下保存发布资源；Branding/PrepareAssets.ps1 仅做 PNG / ICO 格式与尺寸转换。

保留原作者龙腾猫跃、PCL、MeloongCore 及依赖的署名与许可。功能说明见 FEATURES.md，项目首页见仓库 README.md。

