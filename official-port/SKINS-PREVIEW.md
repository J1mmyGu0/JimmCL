# LittleSkin local preview

The user approved this feature for the v1.0.12 release.

Base: original PCL source, JimmCL main `c7b327061c4cdc301663da1577121a34796b0fa2`. Local branch: `codex/littleskin-skins`. Stable version: `1.0.12`.

## Behavior

- The first Resources visit asks users to review source terms and confirm before opening the menu. Declining leaves the previous page active.
- Worlds, server plugins, and skins have the same hover refresh button as the other resource categories.
- The skin search card has a source selector, with LittleSkin as the current option.
- Skins uses LittleSkin's public name search and its supported `likes` (default) and `time` orders, with pagination.
- Two columns at ordinary window widths; additional columns as the resource panel grows. Cards show static front/back images and names. Detail views use the existing full-width subpage navigation and native launcher buttons. The preview scales to the available width and height.
- There is no interactive renderer, WebView, LittleSkin login, browser cookie access, or third-party account integration.
- Preview transfers run at most four at a time, with bounded image decoding/cache, response size limits, deadlines, cancellation, and a refresh action.
- PNG download verifies the SHA-256 supplied by LittleSkin and replaces an existing destination only after the new file is fully written.
- Applying requires the selected Microsoft login. No account login configuration was changed. Expired sessions request sign-in again rather than retrying indefinitely.
- Before upload, the selected Java profile is checked, then its active skin is downloaded and flushed to `JimmCL/skins/<timestamp>-<random>/previous.png`. `restore.json` retains the original variant and URL without account tokens. A profile with no custom skin instead records `restoreDefault: true`; there is no custom PNG in that case. Backup failure, mismatched account, cancelled request, corrupted download or unsupported Java dimensions prevents upload.
- The selected account is checked again immediately before upload. The bearer token is attached only to Minecraft Services requests. Skin refresh/cache writes use the captured UUID.
- Changing skins is an account operation. A timeout after upload starts can have an uncertain outcome; check the current skin before retrying. Completed backups remain available.

## Checks

Build using `official-port/build.ps1`, then `official-port/Skins.Tests/run.ps1 -Dotnet <SDK path>`. `-Live` additionally checks public LittleSkin search, metadata, PNGs, previews and offscreen layouts. The test host never starts the real launcher or submits a real account skin change. Authenticated upload and backup order are exercised through a fake HTTP transport.

Also run the existing Features.Tests and Standalone.Tests, including renamed and stale-sidecar scenarios. No real cross-account or live Microsoft skin replacement has been claimed.

Manual testing: search Chinese/English names; change sort/page; resize to two/three/four columns; open details and return; download a PNG; check offline messaging; sign in and apply a skin; check both the Java account result and the previous skin backup. Repeat in English and Traditional Chinese. Test slow/offline network behavior using Refresh.

## Public API references

- [LittleSkin API guidance](https://manual.littleskin.cn/advanced/api)
- [Public preview/avatar endpoints](https://blessing.netlify.app/api/avatars-and-previews)
- [LittleSkin skin library](https://littleskin.cn/skinlib?filter=skin&sort=likes)
- [Minecraft skin upload contract](https://minecraft.wiki/w/Mojang_API#Upload_skin)

The library's public client currently uses `/skinlib/list` (`filter`, `keyword`, `sort`, `page`), `/skinlib/info/<tid>`, `/textures/<hash>`, `/preview/<tid>?png=1`, and `/avatar/user/<uid>?png=1`. Upstream documents this API as experimental. Errors are recoverable through refresh; identifiers, uploaded skin names and author names remain unchanged.
