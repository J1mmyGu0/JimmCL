# JimmCL workspace

- Keep the desktop available to the user. Build and validate through files and isolated background test hosts; do not open the launcher or use browser/desktop automation unless a task actually requires it.
- The source archive is repository `J1mmyGu0/JimmCL` (stable repository ID `1495679693`), default branch `main`. Resolve its current name through that ID if it is renamed; preserve its current visibility.
- Use the connected GitHub plugin for repository reads and requested updates. It already has push permission. Do not start a browser login, GitHub CLI device flow, or request a personal access token while this connector is working.
- Make changes on a feature branch based on the current main branch. For code issues, open a draft pull request at the start with the problem and verification plan, as soon as the branch has its first change. Keep implementation and test results in that same pull request and mark it ready after verification. README-only changes, including translations and their dedicated visuals, go straight to main after validation. Review the diff, check CI and recheck the base and head before merging through GitHub with the tested head SHA. Never push code directly to main. Verify the merged tree and important files on main.
- Review open contributions individually. Merge only completed, compatible changes and retest the combined result. Keep unfinished or conflicting requests open and explain what prevented merging. Respect requests to defer publishing even after a successful merge.
- The main branch builds the Avalonia desktop launcher. Keep the old WPF build, CE repair prototypes and their build machinery off main. The Windows WPF sources and tests remain on the jimmcl-legacy branch. Preserve the original PCL attribution and all license notices.
- Never upload runtime settings, login/account data, logs, downloaded games, tools or generated binaries into the source tree. Keep the multiplayer modules and shared resources referenced by the desktop projects under upstream/.
- Use bootstrap.ps1 to verify the pinned help archive and build desktop/JimmCL.Desktop.csproj with .NET 10. Run the headless suite with dotnet run --project desktop/Tests -c Release. Run the three offline projects under tests/Multiplayer and audit-dependencies.ps1. Report offline and cross-machine multiplayer results separately.
- Use desktop/packaging/package.py for local packaging and desktop/packaging/check-windows-runtime.py to verify the Windows single-file host. Keep new Windows executables in a dedicated folder under Documents/JimmCL 本地构建.

- Standing user instruction: validate requested changes and keep builds local for testing. Publish only when the user explicitly asks to release that update. Without that request, do not change release manifests, trigger release workflows, create release tags, distribute binaries, or post announcements. For an explicitly requested release, align embedded and artifact versions, publish the verified standalone EXE and SHA-256, then download and verify both channels.

- Keep the repository name, in-app name and Windows product metadata as JimmCL. Use PCL-JimmCL for the public README headings and the default title bar wordmark on hover. The wordmark shows JimmCL at rest. Show both states before the five tabs in navigation demos. Developer 叶满径, retain original PCL author 龙腾猫跃 and identify it as a PCL derivative. Product versions use v1.0.0-style SemVer, with the base PCL version displayed separately. Do not present the project as a theme-unlock tool. Keep existing internal identities/storage compatible.

- Since v1.0.2, user-directed isolation supersedes the earlier storage-compatibility convention: launcher-owned folders, AppData, registry, credential encryption domain, cache and singleton use JimmCL. Preserve resource/assembly identities only. Import preferences/media without tokens or passwords; never mutate original PCL data. Shared Minecraft folders are an explicit user choice and their game files remain shared.

- Since v1.0.6: fresh configurations default to star blue (42) and system display language; preserve explicit existing choices. Pack the current JimmCL as JimmCL.exe in every build type, never fetch an original PCL replacement. Consent uses a separate local revision and is not exported. Client error/report destinations belong to JimmCL; retain upstream provenance/licenses and independent-maintenance notices.

- Since v1.0.9, the user's blue-only direction supersedes previous full-theme support: only original blue (0) and star blue (42) may be used. Unsupported old or manually written theme IDs fall back to star blue. Offer the official PCL snapshot acquisition link for other themes; do not re-enable custom, hidden, or animated palettes.
- Keep all bundled tutorial metadata and prose localized. Use reviewed exact URL pairs for English documentation; when no verified English edition exists, provide local English guidance and explicitly label the Chinese source. Preserve API identifiers, original paths, contributor names, and user-authored help files.
- JimmCL update settings are independent: SystemJimmUpdateMode 0 downloads stable own-repository releases in the background and installs after exit, 1 notifies only, 2 disables automatic checks. Verify size and SHA-256, preserve a rollback EXE, reject concurrent target changes, and never restore the original PCL update service.

- The independent Microsoft OAuth Client ID preview has been discontinued. The stable line continues with the existing service configuration used in v1.0.18.

- Stable JimmCL v1.1.0 replaces the withdrawn independent Microsoft OAuth preview previously published under the same tag.

- Public copy: README.md is English, with reciprocal links to README.zh-CN.md and README.zh-TW.md. Keep it brief: extras over PCL, a light cat tone in Chinese only; plain English without cat persona, credits/licenses and material current limitations; no usage/build architecture essay. Preserve contributor names.
- Release titles are only their version/tag. Notes are very short: one or two sentences for new features, otherwise “Fixed a few bugs.”, with Chinese equivalents and a “Removed Herobrine” easter egg. Keep material warnings such as unavailable Microsoft sign-in and withdrawn status explicit. Documentation/release-copy-only edits do not need a new binary version or duplicate release.

- English project copy must have no cat persona or meow. Chinese may retain 喵, with no full stop immediately after 喵. This supersedes earlier tone guidance.
- Do not place a comma before 喵; no full stop after it. Example: 修复了一些 bug 喵.

- Publish verified releases to GitHub and GitCode only. Do not post to Xiaohongshu, Heybox or other social platforms unless the user explicitly requests a specific announcement. Never put credentials/cookies/account data in source, logs, scripts or GitHub secrets.

- GitHub is the source repository. Publish the same verified Release EXE, SHA-256 and notes to GitCode as an independent download channel. Use GitCode's existing local tag or let its Release API create one on the default branch. Do not synchronize source or require matching commits. Verify the public GitCode downloads separately. Publisher or documentation changes do not backfill older releases.
