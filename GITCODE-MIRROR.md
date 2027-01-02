# GitCode release channel

[GitHub source](https://github.com/J1mmyGu0/JimmCL) · [GitCode downloads](https://gitcode.com/J1mmyGu0/JimmCL/releases)

GitHub hosts the source. The publisher verifies the locally built packages and their checksums before creating a release. GitCode receives the same Windows, macOS and Linux files and release notes.

## Setup and publication

The GitHub Actions secret `GITCODE_TOKEN` needs GitCode API permission to read the repository, create releases and tags, and upload attachments. Keep it in the secret store.

After verifying the GitHub release, request the mirror in `.github/release/gitcode-request.json`. Set `tag` to the published version and `linuxPackages` to `true` for a full release. The **Publish release to GitCode** workflow also supports a manual release-only retry.

## Optional source sync

Run **Synchronize source to GitCode** from GitHub Actions with the reviewed GitHub main commit SHA for a source-only sync. The workflow fast-forwards GitCode main and jimmcl-legacy and adds missing GitHub tags. Existing GitCode tags retain their original commits. Development branches are excluded. Releases and attachments stay in their separate publishing workflow.

For an explicitly requested source update, also set `sourceCommit` to the exact commit in `release-manifest.json`. This requires GitCode repository write access. A push to GitHub main with this request fast-forwards GitCode main, copies the release tag and verifies both references before mirroring the packages. A divergent branch or a conflicting tag stops the sync. Never force-push to resolve a mismatch.

Omit `sourceCommit` for a release-only request. GitCode then reuses its local tag or creates one on its default branch. The GitHub tag always identifies the source for the binaries.

## Verification

The publisher compares the GitHub EXE size and SHA-256 against `SHA256SUMS.txt`, uploads both files, then downloads both from GitCode without credentials and verifies them. A stable release is promoted after verification. An existing attachment with different bytes causes a failure.

[GitCode Release API](https://docs.gitcode.com/docs/apis/post-api-v-5-repos-owner-repo-releases/)

## Client routing

The launcher checks the network country via HTTPS api.country.is (the provider sees the requesting IP; no account data is sent or country response persisted). CN prefers GitCode; other countries prefer GitHub. A four-second detection timeout uses the system region. VPNs can affect this result. Metadata or attachment failures try the other channel. EXE size and SHA-256 checks remain mandatory. Stable updates continue to exclude previews.
