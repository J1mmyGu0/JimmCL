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

## 运行与配置

同目录必须同时保留 `Plain Craft Launcher 2.exe` 与 `ThemePort.Runtime.dll`。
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

此仓库用于私有源码备份，保留上游 LICENCE；没有公开发布发行版。API 未来仍可能因原服务端或原应用配置变更而不可用。
