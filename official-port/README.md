# PCL 主题移植版 v2

第三方本地修改版，原作者：龙腾猫跃。原项目：https://github.com/Meloong-Git/PCL
赞助原作者：https://meloong.com/afd/a/LTCat

v1 是公开源码编译版，缺少官方服务配置。v2 改为以仓库自带的正式版 2.99.1.1 程序为基础，通过小范围 IL 修改连接到主题模块，保留原有登录和 CurseForge 实现及其内置配置。
没有将其他项目的密钥移入源码或环境变量；没有导出用户登录令牌、自动登录账号或提交开发者申请。

## 已修改

- 保留 v1 的 15 个主题、纹理、动态变色和自定义主题。
- 以独立主题模块替换正式版被固定为蓝色的主题刷新方法。
- 恢复版本下载页、版本组件修改、整合包安装相关的本地功能分支。
- 使用独立注册表 `HKCU\Software\PCLThemePortV2` 及独立单实例锁。
- 显示第三方名称，不添加自制版启动说明弹窗。
- 保留微软登录、CurseForge、购买检查、TLS 验证与服务器侧认证；没有绕过账号授权。
- 旧版本中要求虚报年龄的文字替换为按真实信息完成 Xbox 家庭组授权的提示。

原始正式版 EXE SHA-256：`DC4590213F4F63D9A02B7DE64B1919B66C04BF4A402398FB5E005F3897C1CC5C`。
补丁器严格校验此值，不会尝试修改未知版本。

## 单文件打包修复

主题模块现在作为资源内嵌进 EXE，并由模块初始化器提前注册的解析器从内存加载，不需要旁边放 DLL，也不会先解压主题 DLL 到磁盘。
解析器将内存模块对启动器的引用绑定回当前 EXE，支持单独复制和改名。
内嵌模块使用独立程序集标识，旧版 `ThemePort.Runtime.dll` 残留在旁边也不会覆盖它。

## 运行与配置

只需运行 `成品/PCL主题移植版-单文件/Plain Craft Launcher 2.exe`，可以单独复制或改名，无需 `ThemePort.Runtime.dll`。
Client ID 和 CurseForge API 配置保留在原正式版实现中，用户无需再配置环境变量。
登录自己的微软账号仍需要用户正常完成微软网页授权；本次没有替用户完成账号登录。

## 编译与验证

在包含 `upstream` 和 `official-port` 的根目录，用 .NET SDK 10 执行：

```powershell
.\official-port\build.ps1
dotnet build .\official-port\Tests\Tests.csproj -c Release
.\official-port\Tests\bin\Release\net48\Tests.exe --ui
.\official-port\Tests\bin\Release\net48\Tests.exe
```

`--ui` 在进程内构造页面，验证主题控件和版本下载入口，不打开窗口。
默认测试验证主题、微软设备授权请求、带原应用鉴权的 CurseForge 搜索、启动器版本列表加载及其下载引擎获取 1.12.2 客户端文件，并核对 Mojang SHA-1。
测试不会打开浏览器或登录用户账号；下载文件保存在测试程序自己的 `download-check` 文件夹。
测试宿主不会启动 PCL 主窗口。主题模块和补丁器均为 0 警告、0 错误构建。
下载测试验证引擎与文件校验，不等同于完成全部版本依赖安装或启动游戏。

单文件回归测试见 `Standalone.Tests/README.md`。干净目录、改名 EXE、残留旧 DLL 三个场景各通过 24 项检查。

源码保存在上述 GitHub 仓库，本次没有发布发行版二进制，保留上游 LICENCE。API 未来仍可能因原服务端或原应用配置变更而不可用。

## 星空蓝

主题列表新增第 16 个选项：星空蓝（ID 42）。沿用原始配色和标题纹理，使用原有 SettingService 保存与恢复，无需手改 Setup.ini。主题表增加独立一行，重复刷新不会添加重复选项。
