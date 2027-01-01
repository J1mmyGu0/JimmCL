# Community layouts

[简体中文](community-layouts.zh-CN.md)

Open **Settings → Personalization**. The two accent palettes are Original Blue (`BaseTheme: 0`) and Star Blue (`42`).

- **Liquid glass** changes the window and card finish without switching layouts. Choose **Adjust** to change window clarity, edge refraction and card clarity. The title bar stays opaque and the selected navigation button keeps its reflection.
- **Floating sidebar** rounds the controls, detaches the sidebar and enables two columns when space permits. This switch works with either glass or solid surfaces. Turn both switches off for the original appearance.
- **Layout** lets you import presets or open the current JSON directly. Use the editor to validate, preview and export a layout.

Import a JSON file or portable `.jimmtheme` package to preview it. Layouts cannot execute XAML, scripts or assemblies. Applying saves a separate copy under the launcher's `themes` folder. Review custom text, extra metadata and images before sharing. Use **Restore** or **Ctrl+Shift+F12** to recover the cards, font, wallpaper and logo from before the first community layout was applied. Switching layouts preserves this recovery copy.

## Use a local background

Open the folder containing the launcher and place a PNG, JPG, JPEG, BMP or WebP file in `JimmCL/Pictures`. Manage these files in your file manager. There is no background picker in Settings. At startup and when the window regains focus, JimmCL uses the most recently modified readable image in that folder (up to 64 MiB per file). It skips subfolders and damaged files. These personal images stay out of exported layouts.

Remove the images to return to native desktop blur in the default glass layout. If the system cannot provide blur, the launcher uses a light frosted surface.

## Start with a template

- [JimmCL Glass](themes/jimmcl-glass.json) is the official Star Blue preset. It uses desktop blur and left-side navigation.
- [JimmCL Rounded](themes/jimmcl-rounded.json) uses the same layout with solid surfaces. `WindowShape.RoundedLayout` sets the rounded layout switch. Set `WindowShape.CornerRadius` (0–32) and `WindowShape.FloatingSidebar` (boolean) independently of `WindowMaterial`.
- [Blue workbench](themes/blue-workbench.json) includes a full-height launch panel on the left, a toolbar above the cards, and the version choice above Play.
- [Blue studio](themes/blue-studio.json) includes a bottom header, a left launch panel and a resource/settings toolbar below the cards.
- [Blue page workshop](themes/blue-page-workshop.json) demonstrates individual settings/resources page layouts with their own glass materials.

Edit `Name`, `Author`, `Version` and `MinimumLauncherVersion`. The minimum is a numeric launcher version such as `2.0.004`. A package requiring a newer launcher is rejected. `Format` is currently `1`. Missing fields use defaults. Unknown metadata is retained without executing it.

## Layout tree

`Shell` composes the main window. `Home` composes its launch page. `Launch` rearranges the controls inside the 300-wide launch panel. `Pages` maps other existing page ids to individual page layouts. `home` is not a valid Pages entry (use `Home`). Any of these may be omitted to use the built-in layout.

| Node | Properties |
| --- | --- |
| `grid` | `Rows`, `Columns`, `Children`. Tracks use numbers, `Auto`, `*` or `2*` |
| `stack` | `Orientation` (`horizontal` or `vertical`), `Gap`, `Children` |
| `border` | `Padding`, zero or one child, active material |
| `text` | `Text`, `FontSize`, `Ink` |
| `button` | `Text`, `FontSize`, a whitelisted page `Target` |
| `image` | `Asset`, a packaged raster image |
| `slot` | `Slot`, one real launcher component |

Every shell must contain exactly one `header`, `navigation` and `page` slot. Each Home layout must keep one `launch` slot and one `cards` slot. Each `Pages` entry contains exactly one `content` slot for the real page. Slots preserve the existing launcher behavior. Custom buttons navigate to existing pages. They cannot launch games, install files or execute a command.

`Launch` must contain one each of `modes`, `profile`, `play` and `versions`. Allow 49 pixels for modes, a flexible profile row, 54 pixels for Play and 35 pixels for the version picker. The workbench example uses `Rows: "49,*,35,10,54"` to put the version picker above Play. Keep the launch panel full-height at the default 831×555 window size. Put extra toolbars above or below the cards instead of stacking the complete launch panel above them. Use `Auto` for shell navigation columns, so the hidden Home sidebar does not reserve empty space.

For example, `Pages.settings` can place a title and a navigation button above the existing launch settings. `Pages.browse` can put the existing Mod search inside a glass border. Current page ids include `instances`, `instance`, `mods`, `accounts`, `activity`, `online-tasks`, `install`, `horizon`, `lunar`, `browse`, `horizon-mod`, `pack`, `datapack`, `resourcepack`, `shader`, `world`, `plugin`, `skins`, `friends`, `rooms`, `servers`, `settings`, `link-settings`, `appearance`, `system`, `language`, `updates`, `help`, `about`, `tools` and `migration`.

All nodes accept optional `Width`, `Height`, `Margin`, `Align`, `Row`, `Column`, `RowSpan` and `ColumnSpan`. Spacing accepts one, two or four comma-separated nonnegative numbers. `Align` accepts `stretch`, `left`, `center`, `right`. `Ink` accepts `text`, `accent`, `muted`, `surface`, `white`, `transparent`. It cannot contain an arbitrary color.

Limits are 128 nodes per layout, 512 nodes across the package, 12 nested levels and 16 grid tracks. At most 32 page overrides are accepted. Explicit dimensions are 24–2400. Spacing is at most 120. Font size is 8–96. These limits keep malformed packages bounded. Check the preview at a small window size before applying a template.

`Layout` controls `Backdrop` (`desktop` for native blur when there is no local picture, `plain` for the original background or `ice` for a blue gradient), `SidebarSide` (`left`/`right`), `HomeColumns` (1/2), `CardGap` (0–64) and `ContentWidth` (0 for automatic, otherwise 480–1600). At narrow widths, two-column cards fall back to one column.

Exported JSON keeps Chinese text readable and omits redundant layout-node defaults. A missing `RowSpan` still means `1`. A missing `Orientation` still means `vertical`. Unknown extension metadata survives roundtrips. Removing a background or logo only removes unused packaged images. Images still used by a page layout remain available.

## Materials and control styles

`Material` uses `Kind: solid` or `glass`. Supported values are `Opacity` (0.05–1), `Blur` (0–32), `Tint` (0–0.3), `Highlight` (0–1), `Noise` (0–0.2), `CornerRadius` (0–32), `BorderWidth` (0–3), `Shadow` (0–32). A `border` node can set its own `Material`, so different pages and panels can have different surfaces.

`WindowMaterial` optionally gives the entire launcher window its own glass surface. It accepts the same material fields, plus `DesktopBlur` (boolean) and `BackdropOpacity` (0–1). This is separate from the material of cards and individual page borders.

`DesktopBlur: true` requests native desktop blur. The OS controls its radius. `Blur` affects only content within the window. Lower `BackdropOpacity` to let more of the desktop show through. Unsupported systems use a light frosted surface.

`WindowMaterial.Refraction` (0–1) controls how far card and window edges bend the local image. `WindowMaterial.Highlight` (0–1) controls the window rim. Detached panels follow the same settings. The launcher never captures desktop pixels. Older `MotionSpeed` values are ignored.

The card optics take inspiration from [Vitra Launcher's glass design](https://github.com/Davizcbia/Vitra-Launcher/blob/581ab764c580fff71edcbfc38bce23dc5671918a/core/launcher/project-glass/LIQUID_GLASS_WINDOWS.md). JimmCL implements them independently in Avalonia and Skia, sharing a sharp and a blurred texture across the cards in each window.

The [Blue studio example](themes/blue-studio.json) uses `WindowMaterial` with a 0.34 surface opacity, 0.28 backdrop opacity and a 22-pixel corner radius. Text and interactive controls retain their own rendering. The entire window is not faded as one translucent image. Check the result on the target operating system because native backdrop support can differ.

`Styles` contains up to 64 rules with a `Selector` and string-valued `Setters`. Supported control types are `Control`, `Button`, `TextBlock`, `TextBox`, `ComboBox`, `Border`, `StackPanel`, `Grid`, `WrapPanel`, `ScrollViewer`, `CheckBox`, `RadioButton` and `MyCard`. A selector can add one `#Name` or `.class` suffix. Complex selectors and arbitrary property assignment are not supported.

Supported setters are padding, margin, minimum/maximum size, font size/weight, corner radius, border thickness, horizontal/vertical alignment, spacing, opacity, background, foreground and border brush. Colors use built-in palette tokens. Styles do not change account state, actions, bindings or consent dialogs. Removing the community theme restores the underlying control values.

## Cards and assets

`Cards` keeps the existing built-in card kinds and their order/visibility. Custom cards use the launcher's restricted fragment format. Colors must use `Transparent` or a built-in token such as `{DynamicResource JimmBlue}` or `{DynamicResource ColorBrush3}`. A saved local homepage reference cannot be exported as a portable card.

A ZIP contains `theme.json` and image entries under `assets/`, for example `assets/background.png`. `BackgroundAsset`, `LogoAsset` and image nodes refer to these relative names. Raw JSON can read the same `assets/` directory next to the JSON file. No remote images are fetched by the package importer. Use PNG, JPEG or WebP. Filenames and image contents must agree.

Packages are limited to 24 entries, 40 MiB compressed and 32 MiB of images. Each image is at most 8 MiB, 8192 pixels on either edge and 16 megapixels. Files are decoded before acceptance. Duplicate names, path traversal, device names, linked files and missing referenced images are rejected before applying anything. Export to `.jimmtheme` when the configuration includes images. Raw JSON export is available for configurations without assets.
