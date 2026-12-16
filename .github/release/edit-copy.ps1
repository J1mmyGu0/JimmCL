param([Parameter(Mandatory=$true)][string]$ManifestPath)
$ErrorActionPreference = 'Stop'
if (-not $env:GH_TOKEN -or $env:GITHUB_REPOSITORY_ID -ne '1495679693') { throw 'Run in the JimmCL repository workflow.' }
$headers = @{ Authorization="Bearer $env:GH_TOKEN"; Accept='application/vnd.github+json'; 'X-GitHub-Api-Version'='2026-03-10' }
$repo = (Invoke-RestMethod "https://api.github.com/repositories/$env:GITHUB_REPOSITORY_ID" -Headers $headers).full_name
$api = "https://api.github.com/repos/$repo"
$edits = @(Get-Content -LiteralPath $ManifestPath -Raw | ConvertFrom-Json)
if ($edits.Count -eq 0 -or $edits.Count -gt 100) { throw 'Unexpected edit count.' }
function Text-Hash([string]$value) {
    return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($value))).ToLowerInvariant()
}
function Assert-Unchanged($release, $edit) {
    if ($release.tag_name -cne $edit.tag -or $release.name -cne $edit.expectedName -or (Text-Hash ([string]$release.body)) -cne $edit.expectedBodySha256) { throw "Release copy changed concurrently: $($edit.tag)" }
    if ($release.draft -ne $edit.expectedDraft -or $release.prerelease -ne $edit.expectedPrerelease) { throw 'Release state changed.' }
    $assets = @($release.assets | ForEach-Object { "$($_.id)|$($_.name)|$($_.digest)|$($_.size)" } | Sort-Object)
    $expected = @($edit.assets | ForEach-Object { "$($_.id)|$($_.name)|$($_.digest)|$($_.size)" } | Sort-Object)
    if (($assets -join "`n") -cne ($expected -join "`n")) { throw 'Release attachments changed.' }
}
# Preflight every edit before changing any release. Only name/body are patched.
foreach ($edit in $edits) {
    if ($edit.id -le 0 -or $edit.name -cnotmatch '^v[0-9][A-Za-z0-9._-]*$' -or $edit.body.Length -gt 1500) { throw 'Invalid copy edit.' }
    $release = Invoke-RestMethod "$api/releases/$($edit.id)" -Headers $headers
    Assert-Unchanged $release $edit
}
foreach ($edit in $edits) {
    $release = Invoke-RestMethod "$api/releases/$($edit.id)" -Headers $headers
    Assert-Unchanged $release $edit
    $body = @{name=$edit.name; body=$edit.body} | ConvertTo-Json -Depth 4
    $updated = Invoke-RestMethod "$api/releases/$($edit.id)" -Method Patch -Headers $headers -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($body))
    $check = $edit | ConvertTo-Json -Depth 8 | ConvertFrom-Json
    $check.expectedName=$edit.name; $check.expectedBodySha256=Text-Hash $edit.body
    Assert-Unchanged $updated $check
    Write-Output "Updated copy: $($edit.tag)"
}
Write-Output "Updated $($edits.Count) release descriptions; attachments and release states preserved."
