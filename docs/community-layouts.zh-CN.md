# 社区布局与材质

[English](community-layouts.md)

用 JSON 配置或 `.jimmtheme` 布局包，可以重排页面、调整控件样式、设计窗口和卡片的材质。配色固定为原版蓝（`BaseTheme: 0`）或星空蓝（`42`）。

在 **设置 → 个性化** 中，液态玻璃和悬浮圆角可以单独开关。切换时保留原来的卡片、顺序、字体和蓝色选择。

- **液态玻璃**　只切换窗口和卡片的材质。点「调整效果」可调窗口通透度、边缘折射和卡片通透度。点「保存并应用」保留更改，直接返回即可取消。标题栏保持不透明，选中的导航按钮保留反光。
- **悬浮圆角**　启用悬浮侧栏、双列首页和统一圆角。空间不足时卡片自动排成单列，收起侧栏或拉宽窗口可恢复双列。点「调整圆角」更改弧度，再点「应用圆角」。按钮、选择框等按控件尺寸限制弧度。
- **布局配置**　点「导入配置」打开 JSON 或 `.jimmtheme` 预览，确认后再保存。点「编辑配置」可直接修改当前 JSON、校验预览或导出作品。

| 液态玻璃 | 悬浮圆角 | 内置布局下的效果 |
|---|---|---|
| 关 | 关 | 原版布局与实色外观 |
| 开 | 关 | 原版布局与玻璃外观 |
| 关 | 开 | 悬浮侧栏、双列卡片，实色外观 |
| 开 | 开 | 同一套悬浮布局，玻璃外观 |

点「还原外观」或按 **Ctrl+Shift+F12** 会恢复首次应用社区布局前的布局、卡片、字体、背景和标题图标。更换其他社区布局不会覆盖这份恢复记录。账号、游戏路径和启动参数不会被布局包修改或导出。

## 在启动器外更换背景

打开启动器所在的文件夹，把 PNG、JPG、JPEG、BMP 或 WebP 图片放进 `JimmCL/Pictures`。请直接在文件管理器里增删图片，设置菜单里没有选图按钮。启动时和切回窗口时，启动器会读取这个目录下最近修改且能打开的一张图片，跳过子目录、损坏的图片以及大于 64 MiB 的文件。导出布局时不会带上这些个人图片。

移走全部图片后，默认液态玻璃布局会恢复系统桌面模糊。系统不支持模糊时，窗口会使用浅色磨砂底。

## 从示例开始

- [JimmCL Glass 官方配置](themes/jimmcl-glass.json) 对应两个开关都开启，使用星空蓝和示例卡片。
- [JimmCL Rounded 官方配置](themes/jimmcl-rounded.json) 使用同一套布局和实色材质。`WindowShape.RoundedLayout` 表示圆角开关，`WindowShape.CornerRadius` 设置弧度（0–32），`WindowShape.FloatingSidebar` 控制侧栏悬浮。自定义 `Home` 中的启动栏外框优先，避免出现双层边框。
- [冰蓝工作台](themes/blue-workbench.json) 把工具栏放到卡片上方，版本选择放到启动按钮上方。
- [蓝色工作室](themes/blue-studio.json) 把标题导航移到底部，并在卡片下方增加两个快捷入口。
- [逐页布局示例](themes/blue-page-workshop.json) 为启动设置和 Mod 搜索页面分别设置布局和材质。

`Name` 是作品名，`Author` 是作者，`Version` 是作品版本，`MinimumLauncherVersion` 是最低启动器版本，`Format` 当前填写 `1`。版本使用 `1.0.0` 这样的数字格式。JSON 会保留中文，不必把中文写成 Unicode 转义。

## 重组界面

`Shell` 控制主窗口，`Home` 控制启动首页，`Launch` 重排 300 像素宽启动区内部的控件。`Pages` 按页面 ID 分别设置其他页面。首页请使用 `Home`。未填写的部分继续使用内置布局。

| 节点 `Kind` | 用途 |
| --- | --- |
| `grid` | 用 `Rows`、`Columns` 分行分列，支持数字、`Auto`、`*`、`2*` |
| `stack` | 横向或纵向排列 `Children`，用 `Gap` 设置间距 |
| `border` | 包住一个子节点，设置 `Padding` 和独立 `Material` |
| `text` | 文本、字号和内置颜色标记 |
| `button` | 跳转到现有页面，`Target` 填页面 ID |
| `image` | 显示包内的 `Asset` 图片 |
| `slot` | 放入启动器原有的真实功能区 |

`Shell` 必须各保留一个 `header`、`navigation`、`page` 插槽。`Home` 必须各保留一个 `launch`、`cards` 插槽。每个 `Pages` 布局必须保留一个 `content` 插槽，原有的登录、下载和启动操作会继续工作。

`Launch` 必须各保留一个 `modes`、`profile`、`play`、`versions` 插槽。登录方式约需 49 像素，账号区域使用弹性高度，启动按钮约需 54 像素，版本选择约需 35 像素。工作台示例使用 `49,*,35,10,54` 分行，把版本选择移到启动按钮上方。为了适应默认 831×555 窗口，保留完整高度的启动区，把额外工具栏放在卡片上方或下方。外壳导航列使用 `Auto`，避免首页隐藏侧栏后仍留下空白。

节点可以设置尺寸、`Margin`、`Align` 以及网格中的 `Row`、`Column`、`RowSpan`、`ColumnSpan`。边距支持 1、2 或 4 个逗号分隔的非负数字。`Ink` 只能使用 `text`、`accent`、`muted`、`surface`、`white`、`transparent` 等内置标记。

例如 `Pages.settings` 对应启动设置，`Pages.browse` 对应 Mod 搜索，`Pages.skins` 对应皮肤。配置只描述布局和样式，不执行脚本、任意 XAML、命令或外部程序集。

## 玻璃和控件样式

`Material.Kind` 选择 `solid` 或 `glass`。`border` 节点可以设置独立材质。例如把启动面板设成透明玻璃，把卡片设成白色磨砂，窗口底层再用单独的 `WindowMaterial`。

| 字段 | 调节效果 | 范围 |
| --- | --- | --- |
| `Opacity` | 表面不透明度，越小越通透 | 0.05–1 |
| `Blur` | 本地背景模糊半径 | 0–32 |
| `Tint` | 当前蓝色的染色强度 | 0–0.3 |
| `Highlight` | 表面高光 | 0–1 |
| `Noise` | 磨砂颗粒 | 0–0.2 |
| `CornerRadius` | 圆角半径 | 0–32 |
| `BorderWidth` | 边缘线宽 | 0–3 |
| `Shadow` | 阴影 | 0–32 |

`WindowMaterial` 独立控制启动器窗口，卡片材质通过 `Material` 调整。官方预设使用 `Layout.Backdrop` 的 `desktop` 模式。窗口透明度只影响玻璃，文字和按钮保持清晰。

- `DesktopBlur` 为 `true` 时请求系统模糊窗口背后的内容。降低 `BackdropOpacity`（0–1）可增加透光。系统决定模糊强度，不支持时使用浅色磨砂。数字 `Blur` 只控制窗口内的模糊。
- `Refraction`（0–1）控制卡片和窗口边缘的折射。有本地背景图时，边缘会折射图片。启动器不截取桌面。旧版的 `MotionSpeed` 字段会被忽略。
- `WindowMaterial.Highlight`（0–1）控制窗口边缘高光。

官方配置中，底层不透明度为 0.12，表面不透明度为 0.23，边缘折射为 0.74。桌面玻璃只请求一次系统模糊，卡片不重复模糊背景。添加卡片和社交独立窗口使用同一套光影。卡片的折射和高光参考了 [Vitra Launcher 的液态玻璃设计](https://github.com/Davizcbia/Vitra-Launcher/blob/581ab764c580fff71edcbfc38bce23dc5671918a/core/launcher/project-glass/LIQUID_GLASS_WINDOWS.md)，JimmCL 使用 Avalonia 和 Skia 独立绘制。

`Styles` 用控件类型、可选的 `#名称` 或 `.类名` 选择控件。最多可添加 64 条规则，属性值请写成字符串。下面的例子把按钮圆角调到 14，字号调到 15。

```json
{
  "Styles": [
    { "Selector": "Button", "Setters": { "CornerRadius": "14", "FontSize": "15" } }
  ]
}
```

颜色仍使用内置标记。样式不能修改账户、事件或同意条款弹窗。移除社区布局后恢复控件原有值。完整字段和页面 ID 见[英文格式说明](community-layouts.md)。

`Layout.Backdrop` 可选 `desktop`（没有本地图片时显示桌面模糊）、`plain`（原背景）或 `ice`（冰蓝渐变）。`Layout` 还提供侧栏左右位置、卡片列数、卡片间距和内容最大宽度。窄窗口会把双列卡片自动收为单列。

## 图片与分享

`.jimmtheme` 是 ZIP，里面放 `theme.json` 和 `assets/background.png` 等图片。文件名用英文字母或数字开头，其余字符可以用字母、数字、点、下划线和短横线。背景使用 `BackgroundAsset`，图标使用 `LogoAsset`，布局图片使用节点的 `Asset`。支持 PNG、JPEG、WebP。

独立 JSON 也可以引用它旁边 `assets` 文件夹里的图片。需要一起分享图片时，请导出 `.jimmtheme`。清除背景或图标会保留其他页面仍在引用的图片。分享前请检查作者信息、自定义卡片内容、附加字段和图片里有没有私人信息。

启动器只导出作品配置和图片。布局包最多 24 个文件、40 MiB 压缩体积和 32 MiB 图片。单图最多 8 MiB、8192 像素边长、约 1600 万像素。单棵布局树最多 128 个节点、12 层，整个包最多 512 个节点。导入会检查图片、路径、重复名称和版本兼容性。
