# Plain Craft Launcher (PCL) 主题移植版

第三方基于 PCL 独立修改的本地版本，原作者：龙腾猫跃。
原项目：https://github.com/Meloong-Git/PCL
原作者赞助页：https://meloong.com/afd/a/LTCat

## 输入与范围

- 基于正式版源码 2.99.1.1，提交 `827f9a387edb6b54df53ed1edc0c1e07504c7b93`，Release 配置。
- 主题参数来自用户提供的 `Plain Craft Launcher 2.exe`，文件版本 2.99.0.1。
- Beta SHA-256：`178A27E391782AAC310A6BB23F0BDF79587BEA6E09A3FBF005D0876236012B10`。
- 使用 ILSpy 11.3.0.10298 分析 `PCL.ModSecret.ThemeRefresh` 与 `ThemeRefreshMain`，将所需逻辑适配回 VB.NET。无需 Beta 文件即可运行成品。
- 恢复界面中的 15 个主题选项、主题色资源、标题栏渐变、隐藏主题纹理、动态变色和自定义 HSL/渐变设置。保留内部主题 42 的兼容性。
- 标题栏图片使用正式版仓库现有的 `Images/Themes/*.png`。没有复制 Beta 的微软登录、签名、更新或其他鉴权实现。
- 本地主题配色全部可选，不写入官方赞助/隐藏主题解锁记录。设置使用独立的 `HKCU\Software\PCLThemePort`，单实例互斥锁也独立命名。
- 修正自定义/欧皇彩切换到动态主题后渐变残留，以及动态色相递减时的负余数。

## 运行

打开成品目录中的 `Plain Craft Launcher 2.exe`，在「设置 → 个性化」切换主题。
请保留同目录的 DLL 和 `Plain Craft Launcher 2.exe.config`，移动时复制整个目录。
需要 Windows x64 与 .NET Framework 4.8；这台电脑已完成启动和主题界面验证。
程序首次运行会展示原项目的协议提示及移植版说明。

## 上游源码自身的限制

这个成品是正式版源码的第三方构建，不是官方签名发布包。
微软登录需要自行申请并配置环境变量 `PCL_MS_CLIENT_ID`，CurseForge 需要 `PCL_CURSEFORGE_API_KEY`；主题移植不会补齐这些凭据。
原源码中的自动更新、联网通知、百宝箱功能仍未实现。
本次验证覆盖主题功能和程序启动，没有执行 Minecraft 启动或账号登录测试。

## 编译

安装 .NET SDK 10 或更新的兼容 SDK，然后在源码根目录执行：

```powershell
.\build-theme-port.ps1
```

也可指定便携 SDK：

```powershell
.\build-theme-port.ps1 -Dotnet 'C:\path\to\dotnet.exe'
```

脚本读取原始 vbproj 的文件列表，生成临时 `PCL.ThemePort.vbproj`，使用 SDK 的 WPF 编译任务构建 .NET Framework 4.8 程序。
依赖由 NuGet 还原；不需要安装 Visual Studio 或修改 MeloongCore 子模块。
输出：`Plain Craft Launcher 2\bin\ThemePort\net48\`。
保留 SDK 自动生成的 TargetFrameworkAttribute，避免旧版 .NET 路径兼容模式误判扩展路径为非法字符。

若从 Git 检出源码，应执行 `git submodule update --init --recursive`。
如果使用随附源码压缩包，MeloongCore 已包含在其中。

## 验证

```powershell
dotnet build .\ThemePort.Tests\ThemePort.Tests.csproj -c Release
.\ThemePort.Tests\bin\Release\net48\ThemePort.Tests.exe
.\ThemePort.Tests\bin\Release\net48\ThemePort.Tests.exe --read-persisted
```

测试使用独立测试程序目录中的设置，不启动游戏或进行登录。
检查固定主题的 Beta 配色参数、WPF 画刷和颜色资源同步、10 个标题栏纹理、动态色相循环、自定义主题、渐变残留和非法主题回退。
第二次运行通过新进程检查主题与四个自定义参数的保存和恢复。

## 许可与发布状态

保留原项目的 LICENCE 和原作者署名。本地交付没有上传到 GitHub、提交 PR 或公开发布。
仓库 LICENCE 对二次创作和主题功能另有说明；本地交付不表示取得公开分发的授权。
