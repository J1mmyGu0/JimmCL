# JimmCL 源码兼容说明

Jimm Craft Launcher（JimmCL）使用原版 Meloong-Git/PCL 的公开 VB 源码作为产品基础，基准提交为 827f9a387edb6b54df53ed1edc0c1e07504c7b93，PCL 基础版本为 2.99.1.1。

项目的产品版本从 1.0.0 开始独立演进。关于页、Windows 文件版本与更新检查显示 JimmCL 版本，同时注明 PCL 基础版本。内部程序集、项目文件、注册表、资源协议和加密格式中的部分原标识保留，以兼容既有设置与账号资料。

构建入口：official-port/build.ps1；使用 PCL.ThemePort.vbproj 编译原版源码，保留原始署名和许可。构建及服务输入说明见仓库 official-port/README.md，功能说明见 official-port/FEATURES.md。

原作者：龙腾猫跃。JimmCL 开发者：叶满径。原项目：https://github.com/Meloong-Git/PCL 。本项目：https://github.com/J1mmyGu0/JimmCL 。
