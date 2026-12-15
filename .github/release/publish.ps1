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
if ($manifest.assetName -notmatch '^[A-Za-z0-9._-]+\.exe$' -or $manifest.sha256 -notmatch '^[a-fA-F0-9]{64}$') { throw 'Invalid release manifest.' }
$release = $null
try {
    $release = Invoke-RestMethod "$api/releases/tags/$([Uri]::EscapeDataString($manifest.tag))" -Headers $headers
} catch {
    if ([int]$_.Exception.Response.StatusCode -ne 404) { throw }
}
if ($release -and -not $release.draft) {
    $asset = @($release.assets | Where-Object name -eq $manifest.assetName)
    if ($asset.Count -ne 1 -or $asset[0].size -ne $manifest.size -or $asset[0].digest -ne "sha256:$($manifest.sha256.ToLowerInvariant())") {
        throw 'A different published release already uses this tag; choose a new tag instead of replacing it.'
    }
    Write-Output "Release already published and verified: $($release.html_url)"
    exit 0
}

$exe = Join-Path $env:RUNNER_TEMP $manifest.assetName
$output = [IO.File]::Open($exe, [IO.FileMode]::Create)
try {
    foreach ($part in ($manifest.parts | Sort-Object offset)) {
        if ($part.offset -ne $output.Position) { throw 'Release binary parts are out of order.' }
        $blob = Invoke-RestMethod "$api/git/blobs/$($part.sha)" -Headers $headers
        $bytes = [Convert]::FromBase64String($blob.content)
        if ($bytes.Length -ne $part.size) { throw 'A release binary part has the wrong size.' }
        $output.Write($bytes, 0, $bytes.Length)
    }
} finally { $output.Dispose() }
if ((Get-Item -LiteralPath $exe).Length -ne $manifest.size) { throw 'EXE size mismatch.' }
$actual = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
if ($actual -ne $manifest.sha256.ToLowerInvariant()) { throw 'EXE SHA-256 mismatch; refusing to publish.' }
$checksum = Join-Path $env:RUNNER_TEMP 'SHA256SUMS.txt'
[IO.File]::WriteAllText($checksum, "$actual  $($manifest.assetName)`n", [Text.UTF8Encoding]::new($false))

if (-not $release) {
    $body = @{
        tag_name = $manifest.tag
        target_commitish = $manifest.sourceCommit
        name = $manifest.title
        body = $manifest.notes
        draft = $true
        prerelease = $isPrerelease
    } | ConvertTo-Json -Depth 6
    $release = Invoke-RestMethod "$api/releases" -Method Post -Headers $headers -ContentType 'application/json' -Body $body
}
foreach ($file in @($exe, $checksum)) {
    $name = [IO.Path]::GetFileName($file)
    $fileHash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
    $existing = @($release.assets | Where-Object name -eq $name)
    if ($existing.Count) {
        if ($existing.Count -ne 1 -or $existing[0].digest -ne "sha256:$fileHash") { throw "A different draft attachment already exists: $name" }
        continue
    }
    $url = "https://uploads.github.com/repos/$repo/releases/$($release.id)/assets?name=$([Uri]::EscapeDataString($name))"
    $asset = Invoke-RestMethod $url -Method Post -Headers $headers -InFile $file -ContentType 'application/octet-stream'
    if ($asset.state -ne 'uploaded' -or $asset.size -ne (Get-Item -LiteralPath $file).Length -or $asset.digest -ne "sha256:$fileHash") {
        throw "Release attachment verification failed: $name"
    }
}
$publish = @{ draft=$false; prerelease=$isPrerelease; make_latest=$(if ($isPrerelease) { 'false' } else { 'true' }) } | ConvertTo-Json
$release = Invoke-RestMethod "$api/releases/$($release.id)" -Method Patch -Headers $headers -ContentType 'application/json' -Body $publish
if ($release.draft) { throw 'The release is still a draft.' }
Write-Output "Published: $($release.html_url)"
Write-Output "EXE SHA-256: $actual"
"## Published verified standalone EXE`n`n$($release.html_url)`n`nSHA-256: ``$actual``" | Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY
