# Release posts

After publishing and verifying a new JimmCL Release, also post a short Chinese update to the owner's Xiaohongshu and Heybox accounts. The owner has authorized these release announcements; do not ask for approval again for each ordinary announcement.

## Copy

- For Xiaohongshu and Heybox, link the verified GitCode release/download rather than GitHub; verify that the matching EXE exists before posting.
- Include #我的世界 #MC #PCL, and select the corresponding native platform topics when available. Preserve the logo and exact slogan when editing.
- Always attach the existing JimmCL logo (`assets/jimmcl-logo.png`), not an unrelated avatar.
- Include this exact slogan: `把自己想用的小功能塞进 PCL，慢慢改成顺手的样子喵`.
- Chinese social copy should sound like a personal project update, with light cat phrasing and occasional kaomoji. Never use emoji.
- The owner explicitly requested a one-time v1.0.9 introduction on both platforms: explain extras over PCL and this release's changes, rather than only a changelog.
- Describe comparisons with CE as the owner's personal experience; no measured speedup or general superiority claims without comparative tests.

- Title: `JimmCL <version>`; identify test builds in the body.
- Give new features one or two short sentences. For maintenance, use `修复了一些 bug 喵`.
- No comma before 喵 and no full stop after it. English has no cat persona.
- Finish with `移除了 Herobrine` as an easter egg.
- Keep important limitations, especially unavailable Microsoft game sign-in, explicit.
- Use the verified release details. Do not invent testing, approval, downloads or user feedback.
- Keep posts about JimmCL; do not read, edit or publish unrelated personal content.

## Publishing

1. Verify the GitHub Release and its downloadable EXE first.
2. Check the local publishing ledger and recent JimmCL posts to avoid duplicates, including after an interrupted attempt.
3. Use the existing authenticated browser sessions, through supported browser tools. Do not export cookies or copy passwords into scripts, source, logs or GitHub secrets.
4. Xiaohongshu: open `https://creator.xiaohongshu.com`, then its visible publishing interface. Use the available article or image-text flow, with a relevant project image when required.
5. Heybox: open `https://www.xiaoheihe.cn`, then `发布内容`. Select an appropriate Minecraft community using the visible interface.
6. Follow platform-required content declarations accurately. Do not solve a CAPTCHA or accept a new binding agreement without the required user step.
7. Verify the posted result, including pending moderation where applicable. Record each platform's resulting URL and status separately in the local ledger.
8. If a session expires or a verification step blocks publishing, save the copy and ask for that specific step. Do not report a draft or unverified submission as published.

The local ledger is `evidence/social-publish-state.json` in the development workspace; it is not part of the source archive. Use version, platform, status, timestamp and post URL only. Never include credentials, cookies or unrelated account data.

This is part of the agent's release workflow, not an unattended GitHub Actions publisher. GitHub Actions has no access to personal browser sessions. Documentation-only edits and retrospective release-note edits do not create new social posts. Do not backfill old releases unless requested.

Use the JimmCL logo as the first image (cover). Follow it with the user-provided screenshots for v1.0.12. For future releases, capture screenshots from the completed build showing the changes, avoiding personal information.
