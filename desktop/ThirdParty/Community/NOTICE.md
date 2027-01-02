# PCL Community Edition

Source [PCL-Community/PCL-CE at 9599975](https://github.com/PCL-Community/PCL-CE/tree/9599975887603c4d7984b3c909320fd0e60f95d9). Copyright the PCL Community Edition contributors. Licensed under Apache License 2.0 (LICENSE). Paths below this directory follow upstream.

JimmCL changes include local namespaces, standalone .NET platform rules and Avalonia frame scheduling for the segmented navigation control. The launcher supplies its own theme, app lifecycle and control dimensions.

## Avalonia desktop controls

The following files are adapted from the same Apache-2.0 revision. Attribution and license accompany every package.

- `PCL.Launcher/UI/Controls/Feedback/CardShadow.cs` and `MyDropShadow.cs` retain the upstream implementations with JimmCL namespaces.
- `PCL.Core.UI/Animation/Easings/SmoothSpringEasing.cs` retains the spring implementation in the local motion namespace.
- `PCL.Launcher/UI/Controls/Containers/MyCard.cs` adapts the shadow, surface, heading, deferred construction, hover and folding behavior. It uses Avalonia property transitions and the window clock in place of CE application services. The surface uses the JimmCL WPF card opacity, with no dependency on CE blur settings.
- `PCL.Launcher/UI/Controls/Buttons/ButtonMotion.cs` adapts the timing and scale targets of MyButton.axaml.cs to native buttons. The corresponding styles in desktop/App.axaml keep JimmCL colors.
- The desktop shell in desktop/Navigation/Shell.cs and platform setup in desktop/App.axaml.cs adapt the window shadow host and X11 startup from Views/MainWindow.axaml and LinuxPlatformStartup.cs. Navigation paths and the typeface come from JimmCL's original WPF resources.

## Further adaptations from the same CE revision

- `PCL.Launcher/Navigation/PageViewport.cs` uses native text and combo controls and releases evicted cache entries. `PCL.Core.UI/Animation/Easings` includes FluentEasings, EasePower and BackEaseWithPowerOut with local namespaces.
- JimmCL's Navigation/Shell, PageMotion, TitleBar, LaunchPanel and Clients/HorizonPage adapt PageRouter, MyPageLeft, MyPageRight, MyRadioButton, MyListItem and MySkin for the WPF layout and the Avalonia frame clock. ButtonMotion and MyCard preserve the CE timing and add the original install selection behavior.
- Navigation/ComboStyles, FieldStyles, ScrollStyles and MenuStyles adapt MyComboBox, MyComboBoxItem, MyTextBox, MyCheckBox, ScrollBars and Global styles for native Avalonia controls and the local palette.
- Navigation/LoginOverlay, Overlays and TaskView adapt MyMsgLogin, MyExtraButton, TaskManagerHost and PageSpeed UI to local operations. DownloadPages and ResourcesUi adapt DownloadVersionList, InstallLoaderCard, InstallLoaderSelector and PageDownloadInstall to the existing local installer. JimmCL retains separate account and service configuration.
- Navigation/MyLoading adapts UI/Controls/Feedback/MyLoading.cs (rotation origin, swing, sparks and error transitions) to the local frame clock. Navigation/InstallTransition shares the adapted PageDownloadInstall selection transition across the game and Horizon installers. The two static palettes and floating button geometry follow JimmCL's WPF source.
- ResourcesUi/Manage adapts the VirtualizedRows layout for the existing JimmCL Mod list. The outer scroll viewer and 44-DIP rows follow the WPF page. JimmCL continues to manage its own files and selection state.

## Download and instance pages

Adapted from [PCL-CE 4deb50b](https://github.com/PCL-Community/PCL-CE/tree/4deb50b70549534392991a32f63cb2aa6743e2d0) under Apache-2.0. Copyright the PCL Community Edition contributors. The download page module, loader presenters, formatters, installer specifications, instance save pages and control layouts use JimmCL navigation, lifecycle, storage and transfer services. The Cleanroom and LabyMod block images are from PCL.Launcher/Assets/Images/Blocks in that revision.

Navigation and action paths are adapted from [Lucide](https://github.com/lucide-icons/lucide/tree/main/icons). The Lucide and Feather license notices are in ThirdParty/Lucide/LICENSE.
