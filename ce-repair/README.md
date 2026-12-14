# PCL CE 2.15.1 Mod 管理修复预览版

这是一份独立的 CE 修复构建，不替换本仓库的正式版主题移植产品。

## 修复范围

CE 2.15.1 的 `_ConfirmCascadeReady` 在禁用或删除前同步重试全列表的内嵌 JAR 解析；解析因截断、损坏或其他原因失败后，会使用 `ToggleFailed` 文案报告“文件被占用”，甚至没有执行文件操作。`EDModsCore` 也会将单项内嵌解析失败当作占用。

本修复停用启动器的 Jar-in-Jar 关系分析及其连带删除/禁用提示，隐藏关系分析入口。`ResolveCached` 返回空树并标记完成，`JijPending` 恒为 false，取消同步分析前置条件和级联反查。Minecraft 加载器对真正内嵌模组的加载不受影响；模组 JAR 内容不变。

普通模组元数据读取、列表、搜索、启停、删除和更新原有代码保留。真正的文件锁、访问权限和同名冲突处理保留。这不承诺解决所有界面卡顿；未进行大型整合包的完整界面流畅度或游戏启动实测。内嵌关系分析功能明确不可用。

## 构建

需要 .NET 10 SDK。输入是用户提供的原始 `PCL2_CE_Release_x64.exe`，SHA-256 必须为 `168BD8369D5ED4E5478942677562913330EF1D30A5193870AF910BD18198050C`，否则拒绝修改。

```powershell
./ce-repair/build.ps1 -OriginalExe 'C:/path/PCL2_CE_Release_x64.exe'
```

补丁工具解析 .NET 6 格式的 single-file 清单，只改写主程序集并在原文件后附加新程序集和清单，不提取或配置服务密钥。其他 92 个包内文件保持逐字节相同，包括核心库、登录/网络服务和原有依赖。新主程序集元数据版本为 `2.15.1-modfix.1`。

EXE 是基于原版的修改构建，不能沿用原发行者的签名信任。它与原 CE 一样需要 .NET 10 Desktop Runtime x64。CE 的原有上游更新机制保留，安装上游更新可能覆盖本修复。测试版 Release 不改变本仓库正式版主题产品的 latest。

测试源码在 `Tests/`；`HostProbe/` 通过仅对子进程设置的 .NET startup hook 验证单 EXE、改名、包内解析且在启动界面前退出，不是产品启动逻辑的一部分。测试全部使用隔离夹中的合成 Mod，不操作用户实例和存档。

## 上游与许可

- [PCL CE](https://github.com/PCL-Community/PCL-CE)，基准 `v2.15.1` / `1a7653127d578efdb2a9388999a3fdc67d9e49d5`。
- [源码快照](https://github.com/PCL-Community/PCL-CE/tree/1a7653127d578efdb2a9388999a3fdc67d9e49d5)。补丁的完整修改源码位于 `Patcher/Program.cs`，输入校验固定基准。
- 上游已在 [#3989](https://github.com/PCL-Community/PCL-CE/pull/3989) 移除 JiJ，关联 [#3757](https://github.com/PCL-Community/PCL-CE/issues/3757)、[#3785](https://github.com/PCL-Community/PCL-CE/issues/3785)。本补丁针对用户仍在使用的 2.15.1，不冒称完整移植上游重构。
- 保留龙腾猫跃、PCL Community 及依赖作者的署名。CE 上游采用 Apache-2.0，随本目录提供 LICENSE；依赖许可继续包含于程序原有元数据中。
