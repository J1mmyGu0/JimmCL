# JimmCL 构建与验证

产品为 Jimm Craft Launcher（JimmCL）1.0.10，基础版本 PCL 2.99.1.1。主程序从原版 VB 源码编译，不以 CE 作为产品基础。

## 构建

在 Windows 使用 .NET SDK 10：

```powershell
.\bootstrap.ps1
# 或输入已齐备后：
.\official-port\build.ps1
```

输出到 `成品/JimmCL/JimmCL.exe`，运行时为 .NET Framework 4.8，可单独复制或改名。

流程：编译上游依赖和 PCL 源码；ServiceComposer 仅在本地保留固定原版输入已有的 CurseForge 服务配置；Microsoft OAuth 固定使用 JimmCL 自己的 Client ID；封装所需模块和资源。原始输入 SHA-256 必须为 DC4590213F4F63D9A02B7DE64B1919B66C04BF4A402398FB5E005F3897C1CC5C。配置值不会打印或写入源码。用户运行设置、账号、令牌和日志不进入仓库。

产品身份定义位于 `upstream/Plain Craft Launcher 2/Modules/JimmBranding.vb`，更新版本还需同步文件版本、内嵌更新标签和 Release 清单；回归检查覆盖这些位置是否一致。保留内部程序集身份和资源 URI；从 1.0.2 起，注册表、加密域、AppData、临时缓存、实例管理目录与互斥锁使用 JimmCL 独立身份。迁移不复制登录令牌。

## 验证

```powershell
dotnet build official-port/Standalone.Tests -c Release
official-port/Standalone.Tests/bin/Release/net48/Standalone.Tests.exe 成品/JimmCL/JimmCL.exe

./official-port/Features.Tests/Prepare-Fixtures.ps1
dotnet build official-port/Features.Tests -c Release
official-port/Features.Tests/bin/Release/net48/Features.Tests.exe 成品/JimmCL/JimmCL.exe --network

dotnet build official-port/Tests -c Release
official-port/Tests/bin/Release/net48/Tests.exe
```

另行在无 DLL 的改名目录和含旧 DLL 的目录运行 Standalone.Tests（旧 DLL 情形加 `--stale-sidecar`）。Features.Tests 可加 `--engine 引擎目录 --public --install`，检查产品会话类的回环 / 公共节点传输与生产安装流程；`--preview` 在后台渲染关于页，不打开启动器窗口。

测试不登录用户账号，不修改游戏实例和存档。单机双进程传输不等于两台设备跨公网实测。

## 资源与署名

作者头像由叶满径提供，J 图标使用头像的蓝紫配色并参考 PCL 原图标形式。Images/Branding 下保存发布资源；Branding/PrepareAssets.ps1 仅做 PNG / ICO 格式与尺寸转换。

保留原作者龙腾猫跃、PCL、MeloongCore 及依赖的署名与许可。功能说明见 FEATURES.md，项目首页见仓库 README.md。


