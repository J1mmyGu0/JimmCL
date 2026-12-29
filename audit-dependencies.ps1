param([string]$Source = 'https://api.nuget.org/v3/index.json')
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$projects = @(
    'desktop/JimmCL.Desktop.csproj',
    'desktop/Multiplayer/Engine/Multiplayer.Engine.vbproj',
    'desktop/Tests/JimmCL.Layout.Tests.csproj',
    'desktop/packaging/WindowsHost/WindowsHost.csproj',
    'tests/Multiplayer/Terracotta.Tests/Terracotta.Tests.vbproj',
    'tests/Multiplayer/AccountTests/AccountTests.vbproj',
    'tests/Multiplayer/WorkerTests/WorkerTests.vbproj'
)
$vulnerabilities = New-Object System.Collections.Generic.List[string]
foreach ($relative in $projects) {
    $path = Join-Path $root $relative
    if (-not (Test-Path -LiteralPath $path)) { throw "Project is missing: $relative" }
    $output = & dotnet list $path package --vulnerable --include-transitive --source $Source --format json
    if ($LASTEXITCODE -ne 0) { throw "Dependency audit failed to run for $relative" }
    $data = ($output -join "`n") | ConvertFrom-Json
    foreach ($project in $data.projects) {
        foreach ($framework in $project.frameworks) {
            foreach ($group in @('topLevelPackages', 'transitivePackages')) {
                if (-not $framework.PSObject.Properties[$group]) { continue }
                foreach ($package in $framework.$group) {
                    if (-not $package.vulnerabilities) { continue }
                    foreach ($entry in $package.vulnerabilities) {
                        $vulnerabilities.Add(("{0} -> {1} {2} ({3}): {4}" -f $relative, $package.id, $package.resolvedVersion, $entry.severity, $entry.advisoryurl))
                    }
                }
            }
        }
    }
}
if ($vulnerabilities.Count -gt 0) {
    $vulnerabilities | ForEach-Object { Write-Error $_ -ErrorAction Continue }
    throw "Known dependency vulnerabilities were reported for $($vulnerabilities.Count) package(s)."
}
Write-Output "Dependency audit passed for $($projects.Count) projects with no known vulnerabilities."
