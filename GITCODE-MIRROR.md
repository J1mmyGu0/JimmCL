# GitCode mirror

[Source](https://gitcode.com/J1mmyGu0/JimmCL) · [Downloads](https://gitcode.com/J1mmyGu0/JimmCL/releases)

GitHub remains the source of truth. GitCode pulls source history and tags automatically. Release attachments need the separate API publisher in `.github/workflows/mirror-gitcode.yml`.

## One-time setup

Create a GitCode personal access token with only the permissions needed to read this repository and manage its Releases. If repository scoping is available, restrict it to `J1mmyGu0/JimmCL`. Keep a finite expiry and renew it when needed.

In the GitHub repository's **Settings → Secrets and variables → Actions**, save it as **GITCODE_TOKEN**. Do not send it in chat or commit it. The agent must not extract browser cookies as an alternative.

After setup, run **Mirror release to GitCode** with tag `v1.0.9` for the initial stable download. Future successful **Publish verified standalone EXE** runs trigger mirroring automatically. A missing secret produces a clear unconfigured notice; it does not mean mirroring succeeded.

The script checks GitHub's EXE size and SHA-256 against `SHA256SUMS.txt`, waits for the same Git tag on GitCode, uploads through the official API, downloads the GitCode files back and verifies them. Existing different attachments are rejected, not replaced. New releases remain pre-releases until attachment verification finishes. Test builds stay test builds; an older stable release cannot replace GitHub's latest stable release.

No browser is needed for ordinary releases after this setup. Source-only and documentation-only edits do not create new releases. GitHub/Actions or GitCode outages and expired permissions can still stop synchronization; inspect the workflow result before claiming success.

API reference: [Releases](https://atomgit-api-doc.atomgit.com/14.release/overview.html) · [Authentication](https://atomgit-api-doc.atomgit.com/guide/2.auth.html)

## Client routing

The launcher checks the network country via HTTPS api.country.is (the provider sees the requesting IP; no account data is sent or country response persisted). CN prefers GitCode; other countries prefer GitHub. A four-second detection timeout uses the system region. VPNs can affect this result. Metadata or attachment failures try the other channel. EXE size and SHA-256 checks remain mandatory. Stable updates continue to exclude previews.
