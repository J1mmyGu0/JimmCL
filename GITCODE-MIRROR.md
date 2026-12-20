# GitCode release channel

[GitHub source](https://github.com/J1mmyGu0/JimmCL) · [GitCode downloads](https://gitcode.com/J1mmyGu0/JimmCL/releases)

GitHub hosts the source and produces the standalone build. GitCode hosts a separate copy of the verified EXE, checksum and release notes. GitCode reuses an existing local version tag or creates one at its default branch when the release is created. For the source corresponding to the EXE, use the GitHub tag.

## Setup and publication

The GitHub Actions secret `GITCODE_TOKEN` needs GitCode API permission to read the repository, create releases and their tags, and upload attachments. Git push permission is unnecessary. Keep the token in the secret store.

After a successful GitHub build and release, **Build and publish JimmCL** mirrors the release to GitCode in a separate, read-only job and verifies the public downloads. If the mirror fails, the GitHub release remains available; retry with the **Publish release to GitCode** workflow (manual tag) or by updating `.github/release/gitcode-request.json`. Changes to the publisher or documentation do not backfill older releases.

The publisher compares the GitHub EXE size and SHA-256 against `SHA256SUMS.txt`, uploads both files, then downloads both from GitCode without credentials and verifies them. A stable release is promoted after verification. An existing attachment with different bytes causes a failure.

[GitCode Release API](https://docs.gitcode.com/docs/apis/post-api-v-5-repos-owner-repo-releases/)

## Client routing

The launcher checks the network country via HTTPS api.country.is (the provider sees the requesting IP; no account data is sent or country response persisted). CN prefers GitCode; other countries prefer GitHub. A four-second detection timeout uses the system region. VPNs can affect this result. Metadata or attachment failures try the other channel. EXE size and SHA-256 checks remain mandatory. Stable updates continue to exclude previews.
