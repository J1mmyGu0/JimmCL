# PCL theme port workspace

- Keep the desktop available to the user. Build and validate through files and isolated background test hosts; do not open the launcher or use browser/desktop automation unless a task actually requires it.
- The source archive is repository `J1mmyGu0/PCL2-Theme` (stable repository ID `1495679693`), default branch `main`. Resolve its current name through that ID if it is renamed; preserve its current visibility.
- Use the connected GitHub plugin for repository reads and requested updates. It already has push permission. Do not start a browser login, GitHub CLI device flow, or request a personal access token while this connector is working.
- For updates: inspect the current remote state, create a tree from the existing tree with only reviewed source changes, create a commit, then update `main` using `expected_sha` to prevent overwriting concurrent work. Read important files back from `main` to verify completion.
- If this is the development workspace, `github-source/` is the clean source archive: sync reviewed changes from `official-port/` into it before uploading. In a repository clone, `official-port/` is directly at the root. Preserve upstream attribution and licenses.
- Never upload runtime settings, login/account data, logs, downloaded games, `tools/`, or generated EXE/DLL output into the source tree. Publishing verified EXE builds as Release attachments is authorized. Third-party library inputs already present under upstream are intentional source-build dependencies.
- The normal build entry is `official-port/build.ps1`; standalone validation is `official-port/Standalone.Tests`. Its clean, renamed, and stale-sidecar cases must work with the embedded module loaded from memory.

- Standing user instruction: after each requested PCL change, validate it, update this GitHub repository, bump the embedded release version, publish a new Release with the verified standalone EXE and SHA-256, and download it back to verify. Do not wait for a separate reminder or approval. Use the connected GitHub API and existing release workflow without browser control. Keep source and artifact versions aligned.
