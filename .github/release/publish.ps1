param([Parameter(Mandatory=$true)][string]$ManifestPath)
$ErrorActionPreference = 'Stop'
if (-not $env:GH_TOKEN -or -not $env:GITHUB_REPOSITORY_ID) { throw 'Run this script in the repository GitHub Actions job.' }
$headers = @{
    Authorization = "Bearer $env:GH_TOKEN"
    Accept = 'application/vnd.github+json'
    'X-GitHub-Api-Version' = '2026-03-10'
}
$repo = (Invoke-RestMethod "https://api.github.com/repositories/$env:GITHUB_REPOSITORY_ID" -Headers $headers).full_name
$api = "https://api.github.com/repos/$repo"
$manifest = Get-Content -LiteralPath $ManifestPath -Raw | ConvertFrom-Json
if ($manifest.withdrawTags) {
    foreach ($tag in $manifest.withdrawTags) {
        if ($tag -notmatch '^v(2\.15\.1-ce-modfix\.[12]|1\.0\.4)$') { throw 'Unexpected withdrawal tag' }
        $withdraw = Invoke-RestMethod "$api/releases/tags/$tag" -Headers $headers
        if (-not $withdraw.draft) {
            $withdraw = Invoke-RestMethod "$api/releases/$($withdraw.id)" -Method Patch -Headers $headers -ContentType 'application/json' -Body (@{draft=$true; make_latest='false'} | ConvertTo-Json)
        }
        if (-not $withdraw.draft) { throw "Release withdrawal failed: $tag" }
        Write-Output "Withdrawn to private draft: $tag"
    }
    exit 0
}
$isPrerelease = $manifest.prerelease -eq $true
$tag = $manifest.tag
if ($tag -isnot [string] -or $tag -cnotmatch '\Av(?:1\.[0-9]+\.[0-9]+[br]?|2\.[0-9]+\.[0-9]+)(?:-pre\.[1-9][0-9]*)?\z' -or
    $manifest.assetName -isnot [string] -or $manifest.assetName -cne "JimmCL-$tag.exe" -or
    $manifest.sourceCommit -isnot [string] -or $manifest.sourceCommit -cnotmatch '\A[a-f0-9]{40}\z' -or
    ($tag.StartsWith('v2.') -and ($manifest.title -cne $tag -or $isPrerelease -ne $tag.Contains('-pre.')))) {
    throw 'Invalid release manifest identity.'
}

# Keep one canonical Windows EXE and SHA256SUMS.txt. Desktop ZIPs each
# have their own checksum so the updater can verify the selected build.
$binaries = @($manifest)
$hasMac = $null -ne $manifest.PSObject.Properties['macOS']
$hasLinux = $null -ne $manifest.PSObject.Properties['linux']
$replace = $null -ne $manifest.PSObject.Properties['replaceRelease']
$stableDesktop = $tag -cmatch '\Av2\.[0-9]+\.[0-9]+\z'
# v2.0.0 shipped Windows only, v2.0.001 added both Macs. All subsequent
# stable desktop releases must include the full set before publication.
$requiresLinux = $stableDesktop -and $tag -cnotin @('v2.0.0', 'v2.0.001')
if ($hasLinux -ne $requiresLinux -or ($hasLinux -and !$hasMac)) {
    throw 'Unexpected or incomplete desktop platform set.'
}
if ($hasMac -and (!$stableDesktop -or $manifest.prerelease -isnot [bool] -or
        $manifest.notes -isnot [string] -or [string]::IsNullOrWhiteSpace($manifest.notes))) {
    throw 'Platform updates require a stable desktop release and release notes.'
}
if ($manifest.notes -is [string] -and
    $manifest.notes -match '(?m)^[ \t]*(?:简体|简体中文|繁體|繁體中文|中文)[ \t]*$') {
    throw 'Release note language headers require a colon (简体： / 繁體：).'
}
if ($replace) {
    # Only this specific, verified publication may be replaced in place.
    $old = $manifest.replaceRelease
    if (!$hasMac -or $env:GITHUB_REPOSITORY_ID -cne '1495679693' -or $tag -cne 'v2.0.001' -or
        $old -isnot [PSCustomObject] -or [string]$old.id -cne '503211668' -or
        [string]$old.commit -cne '849b6edbb1109bd017e96f1fd21cfc85fecc20a4' -or
        [string]$old.sha256 -cne '9a053cd269dae604bda2775bcf94aa2e36b419c898a01ccf85898ca8716c1ebd' -or
        [string]$old.checksumSha256 -cne 'b4a5d88394a46be857557267e5d0e54875b0bc71192e2be047df76801a4c70c2' -or
        $manifest.sourceCommit -eq $old.commit -or $manifest.sha256 -eq $old.sha256) {
        throw 'Unapproved release replacement.'
    }
    $previous = [ordered]@{
        'JimmCL-v2.0.001.exe' = @{ size = 16266806; sha256 = $old.sha256 }
        'SHA256SUMS.txt' = @{ size = 86; sha256 = $old.checksumSha256 }
    }
    $releaseUrl = "$api/releases/$($old.id)"
}
if ($hasMac) {
    if ($manifest.macOS -isnot [array] -or $manifest.macOS.Count -ne 2) {
        throw 'A stable macOS release requires exactly two architectures.'
    }
    foreach ($rid in 'osx-arm64', 'osx-x64') {
        $entry = @($manifest.macOS | Where-Object { $_.assetName -is [string] -and $_.assetName -ceq "JimmCL-$tag-$rid.zip" })
        if ($entry.Count -ne 1) { throw "Expected one macOS ZIP for $rid." }
        $binaries += $entry[0]
    }
}
if ($hasLinux) {
    if ($manifest.linux -isnot [array] -or $manifest.linux.Count -ne 1 -or
        $manifest.linux[0].assetName -isnot [string] -or $manifest.linux[0].assetName -cne "JimmCL-$tag-linux-x64.zip") {
        throw 'A Linux release requires exactly one Linux x64 ZIP.'
    }
    $binaries += $manifest.linux[0]
}

# Additional Linux artifacts are complete sets. Only the portable ZIP for
# each architecture is eligible for the launcher's in-place update flow.
$withPackages = $null -ne $manifest.PSObject.Properties['linuxPackages']
$append003 = $withPackages -and $tag -ceq 'v2.0.003'
if ($withPackages) {
    $names = @("JimmCL-$tag-linux-arm64.zip")
    foreach ($arch in 'x64', 'arm64') {
        foreach ($format in 'deb', 'rpm', 'AppImage') {
            $names += "JimmCL-$tag-linux-$arch.$format"
        }
    }
    foreach ($arch in 'x86_64', 'aarch64') {
        $names += "jimmcl-$($tag.Substring(1))-1-$arch.pkg.tar.zst"
    }
    if (!$hasLinux -or $replace -or $manifest.linuxPackages -isnot [array] -or
        $manifest.linuxPackages.Count -ne $names.Count) {
        throw 'Incomplete Linux package set.'
    }
    foreach ($name in $names) {
        $match = @($manifest.linuxPackages | Where-Object { $_.assetName -is [string] -and $_.assetName -ceq $name })
        if ($match.Count -ne 1) { throw "Expected exactly one Linux package named $name" }
        $binaries += $match[0]
    }
}

function Assert-Binary($binary) {
    if ($binary.sha256 -isnot [string] -or $binary.sha256 -cnotmatch '\A[0-9a-fA-F]{64}\z' -or $binary.size -notmatch '\A[1-9][0-9]*\z' -or
        [long]$binary.size -gt 1GB -or $binary.parts -isnot [array] -or !$binary.parts.Count) {
        throw 'Invalid release binary metadata.'
    }
    [long]$offset = 0
    foreach ($part in ($binary.parts | Sort-Object offset)) {
        if ($part.sha -isnot [string] -or $part.sha -cnotmatch '\A[0-9a-f]{40}\z' -or $part.offset -notmatch '\A[0-9]+\z' -or
            [long]$part.offset -ne $offset -or $part.size -notmatch '\A[1-9][0-9]*\z' -or [long]$part.size -gt 1GB) {
            throw 'Invalid release part metadata.'
        }
        $offset += [long]$part.size
    }
    if ($offset -ne $binary.size) { throw 'Release parts do not match the specified size.' }
}

function Restore-Binary($binary, $path) {
    $output = [IO.File]::Open($path, [IO.FileMode]::Create)
    try {
        foreach ($part in ($binary.parts | Sort-Object offset)) {
            $blob = Invoke-RestMethod "$api/git/blobs/$($part.sha)" -Headers $headers -MaximumRetryCount 2 -RetryIntervalSec 2
            if ($blob.sha -cne $part.sha -or $blob.encoding -cne 'base64') { throw 'Unexpected release blob.' }
            $bytes = [Convert]::FromBase64String($blob.content)
            if ($bytes.Length -ne $part.size -or $part.offset -ne $output.Position) { throw 'Invalid binary part.' }
            $output.Write($bytes, 0, $bytes.Length)
        }
    } finally { $output.Dispose() }
    if ((Get-Item -LiteralPath $path).Length -ne $binary.size -or
        (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $binary.sha256) {
        throw "Release binary integrity check failed: $($binary.assetName)"
    }
}

# Pre-compute the complete allowlist before creating a draft or uploading anything.
$files = [ordered]@{}
foreach ($binary in $binaries) {
    Assert-Binary $binary
    $name = $binary.assetName
    $digest = $binary.sha256.ToLowerInvariant()
    $sidecar = if ($name -ceq $manifest.assetName) { 'SHA256SUMS.txt' } else { "$name.sha256" }
    $path = Join-Path $env:RUNNER_TEMP $sidecar
    [IO.File]::WriteAllText($path, "$digest  $name`n", [Text.UTF8Encoding]::new($false))
    $files[$sidecar] = @{ size = (Get-Item -LiteralPath $path).Length; sha256 = (Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant() }
    $files[$name] = $binary
}

function Assert-Asset($asset, $name, $expected = $files[$name]) {
    if (!$expected -or $asset.name -cne $name -or $asset.state -cne 'uploaded' -or
        $asset.size -ne $expected.size -or $asset.digest -ne "sha256:$($expected.sha256)") {
        throw "Unexpected or conflicting release attachment: $name"
    }
}

function Assert-Release($release, [switch]$Complete) {
    if ($release.id -notmatch '\A[1-9][0-9]*\z' -or $release.tag_name -cne $tag -or
        $release.prerelease -ne $isPrerelease -or $release.name -cne $manifest.title -or
        ($hasMac -and $release.target_commitish -cne $manifest.sourceCommit -and
            !($replace -and $release.target_commitish -ceq $old.commit))) {
        throw 'Release identity changed.'
    }
    foreach ($asset in $release.assets) {
        if ($files.Keys -cnotcontains $asset.name) { throw 'Unknown release attachment.' }
        Assert-Asset $asset $asset.name
    }
    foreach ($name in $files.Keys) {
        $count = @($release.assets | Where-Object name -CEQ $name).Count
        $required = $Complete -or (!$release.draft -and $name -cin @($manifest.assetName,'SHA256SUMS.txt'))
        if ($count -gt 1 -or ($required -and !$count)) { throw "Missing or duplicate release attachment: $name" }
    }
}

function Get-ReplacementState([switch]$Draft, [switch]$Complete) {
    $current = Invoke-RestMethod $releaseUrl -Headers $headers
    $ref = Invoke-RestMethod "$api/git/ref/tags/$tag" -Headers $headers
    # For an existing tag GitHub may preserve the original target_commitish.
    # Always check the actual commit via the Git ref before cleanup and publication.
    $commit = $ref.object.sha
    if ($current.id -ne $old.id -or $current.name -cne $tag -or $current.tag_name -cne $tag -or
        $current.prerelease -ne $false -or $current.immutable -or $current.draft -isnot [bool] -or
        ($Draft -and !$current.draft) -or $ref.object.type -cne 'commit' -or
        $commit -cnotin @($old.commit, $manifest.sourceCommit) -or
        $current.target_commitish -cnotin @($old.commit, $commit)) {
        throw 'Release or tag no longer matches the approved replacement.'
    }

    # A retry may see the original pair, renamed backups, or a partially uploaded
    # draft. Reject unknown assets and never remove a file based on its name alone.
    $backups = @{}
    $uploaded = @{}
    $seen = @{}
    foreach ($asset in $current.assets) {
        $name = $asset.name
        if ($seen.ContainsKey($name) -or $asset.id -notmatch '\A[1-9][0-9]*\z') { throw 'Duplicate or invalid replacement asset.' }
        $seen[$name] = $true
        $original = $name -creplace '\.previous\z', ''
        if ($previous.Keys -ccontains $original -and $asset.digest -eq "sha256:$($previous[$original].sha256)") {
            Assert-Asset $asset $name $previous[$original]
            if ($backups.ContainsKey($original) -or (!$current.draft -and $name -cne $original) -or
                ($commit -ceq $manifest.sourceCommit -and (!$current.draft -or $name -ceq $original))) {
                throw 'Unexpected original release asset.'
            }
            $backups[$original] = $asset
        } else {
            if ($files.Keys -cnotcontains $name) { throw 'Unapproved replacement attachment.' }
            Assert-Asset $asset $name
            $uploaded[$name] = $asset
        }
    }
    if ($commit -ceq $old.commit -and ($backups.Count -ne 2 -or (!$current.draft -and $uploaded.Count))) {
        throw 'Original publication is incomplete or has changed.'
    }
    if (($Complete -or $commit -ceq $manifest.sourceCommit) -and $uploaded.Count -ne $files.Count) {
        throw 'Incomplete replacement release.'
    }
    if (!$current.draft -and $commit -ceq $manifest.sourceCommit) { Assert-Release $current -Complete }
    return @{ release = $current; commit = $commit; backups = $backups }
}

function Start-Replacement {
    $state = Get-ReplacementState
    if (!$state.release.draft -and $state.commit -ceq $manifest.sourceCommit) { return $state.release }
    $source = Invoke-RestMethod "$api/git/commits/$($manifest.sourceCommit)" -Headers $headers
    if ($source.sha -cne $manifest.sourceCommit) { throw 'Unknown replacement source commit.' }
    foreach ($binary in $binaries) {
        Restore-Binary $binary (Join-Path $env:RUNNER_TEMP $binary.assetName)
    }
    # Do not withdraw the public release until every replacement file is ready.
    $state = Get-ReplacementState
    if (!$state.release.draft) {
        if ($state.commit -cne $old.commit) { throw 'Release changed while verifying files.' }
        $null = Invoke-RestMethod $releaseUrl -Method Patch -Headers $headers -ContentType 'application/json' -Body (@{draft=$true;make_latest='false'} | ConvertTo-Json)
        $state = Get-ReplacementState -Draft
    }
    foreach ($name in $previous.Keys) {
        $asset = $state.backups[$name]
        if (!$asset -or $asset.name -cne $name) { continue }
        $body = @{name="$name.previous"} | ConvertTo-Json
        $renamed = Invoke-RestMethod "$api/releases/assets/$($asset.id)" -Method Patch -Headers $headers -ContentType 'application/json' -Body $body
        Assert-Asset $renamed "$name.previous" $previous[$name]
        $state = Get-ReplacementState -Draft
        if ($state.backups[$name].id -ne $asset.id -or $state.backups[$name].name -cne "$name.previous") {
            throw 'Failed to preserve original release asset.'
        }
    }
    return $state.release
}

function Complete-Replacement($draft) {
    $state = Get-ReplacementState -Draft -Complete
    if ($state.release.body -cne $draft.body) { throw 'Release notes changed during replacement.' }
    if ($state.commit -ceq $old.commit) {
        $body = @{sha=$manifest.sourceCommit;force=$true} | ConvertTo-Json
        $null = Invoke-RestMethod "$api/git/refs/tags/$tag" -Method Patch -Headers $headers -ContentType 'application/json' -Body $body
        $state = Get-ReplacementState -Draft -Complete
    }
    # Only clear verified backups while the draft has the complete new set
    # and the tag already points at the new source. Recheck between deletions.
    foreach ($name in $previous.Keys) {
        if ($state.commit -cne $manifest.sourceCommit) { throw 'Replacement tag was not updated.' }
        $asset = $state.backups[$name]
        if (!$asset) { continue }
        Assert-Asset $asset "$name.previous" $previous[$name]
        $null = Invoke-RestMethod "$api/releases/assets/$($asset.id)" -Method Delete -Headers $headers
        $state = Get-ReplacementState -Draft -Complete
    }
    if ($state.backups.Count -or $state.commit -cne $manifest.sourceCommit) { throw 'Replacement cleanup incomplete.' }
    return $state.release
}

if ($replace) {
    $release = Start-Replacement
} else {
    $release = $null
    try {
        $release = Invoke-RestMethod "$api/releases/tags/$tag" -Headers $headers
    } catch {
        if ([int]$_.Exception.Response.StatusCode -ne 404) { throw }
    }
    if ($release) { Assert-Release $release }
}
$published = $release -and !$release.draft
if ($append003) {
    if (!$published -or $release.immutable -or $env:GITHUB_REPOSITORY_ID -cne '1495679693' -or
        $release.id -ne 503423222 -or $manifest.sourceCommit -cne '47d5f030b7475645aed590dab0c0ca5f676f2fe9') {
        throw 'Expected the original public v2.0.003 release.'
    }
    # Assert-Release has already compared the sizes and digests. An existing
    # attachment must never disappear or be replaced while adding packages.
    foreach ($binary in (@($manifest) + $manifest.macOS + $manifest.linux)) {
        $sidecar = if ($binary.assetName -ceq $manifest.assetName) { 'SHA256SUMS.txt' } else { "$($binary.assetName).sha256" }
        if ($release.assets.name -cnotcontains $binary.assetName -or $release.assets.name -cnotcontains $sidecar) {
            throw 'Missing original Linux, macOS or Windows attachment.'
        }
    }
}
if ($published -and !$hasMac) {
    Write-Output "Release already published and verified: $($release.html_url)"
    exit 0
}
if ($published) {
    $ref = Invoke-RestMethod "$api/git/ref/tags/$tag" -Headers $headers
    if ($ref.object.sha -cne $manifest.sourceCommit) { throw 'Published tag no longer matches source.' }
}
foreach ($binary in $binaries) {
    if ($replace -or ($release -and $release.assets.name -ccontains $binary.assetName)) { continue }
    Restore-Binary $binary (Join-Path $env:RUNNER_TEMP $binary.assetName)
}

if (!$release) {
    $body = @{
        tag_name = $tag
        target_commitish = $manifest.sourceCommit
        name = $manifest.title
        body = $manifest.notes
        draft = $true
        prerelease = $isPrerelease
    } | ConvertTo-Json -Depth 6
    $release = Invoke-RestMethod "$api/releases" -Method Post -Headers $headers -ContentType 'application/json; charset=utf-8' -Body $body
    if (!$release.draft) { throw 'Expected a draft release.' }
    Assert-Release $release
}
$releaseUrl = "$api/releases/$($release.id)"
foreach ($name in $files.Keys) {
    if ($release.assets.name -ccontains $name) { continue }
    $file = Join-Path $env:RUNNER_TEMP $name
    $url = "https://uploads.github.com/repos/$repo/releases/$($release.id)/assets?name=$([Uri]::EscapeDataString($name))"
    $asset = Invoke-RestMethod $url -Method Post -Headers $headers -InFile $file -ContentType 'application/octet-stream'
    Assert-Asset $asset $name
}

# Never change latest or draft flags when appending to an existing publication.
if ($replace -and !$published) {
    $before = Complete-Replacement $release
} else {
    $before = Invoke-RestMethod $releaseUrl -Headers $headers
    Assert-Release $before -Complete
}
if ($before.id -ne $release.id -or $before.draft -ne $release.draft -or $before.body -cne $release.body) {
    throw 'Release state changed during upload.'
}
$patch = @{ body = $manifest.notes }
if (!$published) {
    if ($replace) { $patch.target_commitish = $manifest.sourceCommit }
    $patch.draft = $false
    $patch.make_latest = if ($isPrerelease) { 'false' } else { 'true' }
}
if (!$published -or $before.body -cne $manifest.notes) {
    $before = Invoke-RestMethod $releaseUrl -Method Patch -Headers $headers -ContentType 'application/json; charset=utf-8' -Body ($patch | ConvertTo-Json)
}
if ($replace) {
    $final = Get-ReplacementState -Complete
    if ($final.commit -cne $manifest.sourceCommit) { throw 'Published release tag mismatch.' }
    $before = $final.release
}
Assert-Release $before -Complete
if ($before.draft -or $before.id -ne $release.id -or $before.body -cne $manifest.notes) { throw 'Published release verification failed.' }
Write-Output "Published: $($before.html_url)"
"## Verified release $tag`n`n$($before.html_url)" | Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY
foreach ($binary in $binaries) {
    "$($binary.assetName)  $($binary.sha256)" | Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY
}

# Retire only the superseded release, after the replacement is public and latest.
if ($replace -and $manifest.withdrawAfterPublish -ceq 'v2.0.0') {
    $latest = Invoke-RestMethod "$api/releases/latest" -Headers $headers
    Assert-Release $latest -Complete
    if ($latest.draft -or $latest.id -ne $old.id) { throw 'Replacement is not latest.' }
    $priorUrl = "$api/releases/502462614"
    $prior = Invoke-RestMethod $priorUrl -Headers $headers
    $priorTag = Invoke-RestMethod "$api/git/ref/tags/v2.0.0" -Headers $headers
    if ($prior.id -ne 502462614 -or $prior.tag_name -cne 'v2.0.0' -or $prior.name -cne 'v2.0.0' -or
        $prior.prerelease -ne $false -or $prior.assets.Count -ne 2 -or
        $priorTag.object.sha -cne 'dcfd0448064342925d39ae702f86b9e1c8f2893c' -or
        $prior.target_commitish -cne $priorTag.object.sha) { throw 'Unexpected v2.0.0 release.' }
    Assert-Asset ($prior.assets | Where-Object id -eq 965386284) 'JimmCL-v2.0.0.exe' @{
        size=16991282; sha256='e36f60030225a4a3629a4de11026de43993b0865e4e015a51e8b0b54d7bcecd3'
    }
    Assert-Asset ($prior.assets | Where-Object id -eq 965386437) 'SHA256SUMS.txt' @{
        size=84; sha256='bf58dd06fbb2a51bfdc7cf7de649fb1ee65a7886ab341e21730ea4a0b8d7dbf3'
    }
    if (!$prior.draft) {
        $prior = Invoke-RestMethod $priorUrl -Method Patch -Headers $headers -ContentType 'application/json' -Body (@{
            draft=$true; make_latest='false'
        } | ConvertTo-Json)
    }
    if (!$prior.draft -or $prior.tag_name -cne 'v2.0.0' -or $prior.assets.Count -ne 2) {
        throw 'Unable to confirm v2.0.0 draft.'
    }
    Write-Output 'Verified v2.0.0 draft with both original assets.'
}
