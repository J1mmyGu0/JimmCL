# JimmCL workspace

- Keep the desktop available to the user. Build and validate through files and isolated background test hosts; do not open the launcher or use browser/desktop automation unless a task actually requires it.
- The source archive is repository `J1mmyGu0/JimmCL` (stable repository ID `1495679693`), default branch `main`. Resolve its current name through that ID if it is renamed; preserve its current visibility.
- Use the connected GitHub plugin for repository reads and requested updates. It already has push permission. Do not start a browser login, GitHub CLI device flow, or request a personal access token while this connector is working.
- Make changes on a feature branch based on the current main branch. Open a pull request with test results for every change. Review the diff, check CI and recheck the base and head before merging through GitHub with the tested head SHA. Never push changes directly to main. Verify the merged tree and important files on main.
- Review open contributions individually. Merge only completed, compatible changes and retest the combined result. Keep unfinished or conflicting requests open and explain what prevented merging. Respect requests to defer publishing even after a successful merge.
- If this is the development workspace, `github-source/` is the clean source archive: sync reviewed changes from `official-port/` into it before uploading. In a repository clone, `official-port/` is directly at the root. Preserve upstream attribution and licenses.
- Never upload runtime settings, login/account data, logs, downloaded games, `tools/`, or generated EXE/DLL output into the source tree. Publishing verified EXE builds as Release attachments is authorized. Third-party library inputs already present under upstream are intentional source-build dependencies.
- The normal build entry is `official-port/build.ps1`; standalone validation is `official-port/Standalone.Tests`. Its clean, renamed, and stale-sidecar cases must work with the embedded module loaded from memory.
- Product base is the original Meloong-Git/PCL public VB source, compiled through `upstream/Plain Craft Launcher 2/PCL.ThemePort.vbproj`. Do not base further changes on PCL CE or publish CE repair builds. The two CE preview Releases were withdrawn at the user's request. `ce-upstream/` and `ce-repair/` are historical research, not product inputs.
- `official-port/ServiceComposer` retains the existing original launcher's service configuration inside the source-built output without printing it or committing values. New features are implemented in the original source. Keep its original Mod manager; never introduce the CE Mod manager or CE runtime/core dependencies.
- Run official-port/Features.Tests, the standalone and integration checks, and the offline Terracotta, Lolia and server tests for multiplayer changes. Report offline and cross-machine multiplayer results separately.

- Standing user instruction: after each requested PCL change, validate it, update this GitHub repository, bump the embedded release version, publish a new Release with the verified standalone EXE and SHA-256, and download it back to verify. Do not wait for a separate reminder or approval. Use the connected GitHub API and existing release workflow without browser control. Keep source and artifact versions aligned.

- Keep the repository name, in-app name and Windows product metadata as JimmCL. Use PCL-JimmCL for the public README headings and the default title bar wordmark on hover. The wordmark shows JimmCL at rest. Show both states before the five tabs in navigation demos. Developer 叶满径, retain original PCL author 龙腾猫跃 and identify it as a PCL derivative. Product versions use v1.0.0-style SemVer, with the base PCL version displayed separately. Do not present the project as a theme-unlock tool. Keep existing internal identities/storage compatible. Release output is 成品/JimmCL/JimmCL.exe.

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

- Standing user authorization: after each new JimmCL Release is verified, publish a brief Chinese release announcement to the owner's Xiaohongshu and Heybox accounts, using existing browser sessions. Follow SOCIAL-PUBLISHING.md for copy, deduplication, verification and blockers. No backfill or social post for documentation-only changes. Never put credentials/cookies/account data in source, logs, scripts or GitHub secrets.

- GitHub is the source repository. Publish the same verified Release EXE, SHA-256 and notes to GitCode as an independent download channel. Use GitCode's existing local tag or let its Release API create one on the default branch. Do not synchronize source or require matching commits. Verify the public GitCode downloads separately. Publisher or documentation changes do not backfill older releases.
