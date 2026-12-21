param([string]$Source = 'https://api.nuget.org/v3/index.json')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$projects = @(
    'upstream\PCLCS\PCLCS.csproj',
    'upstream\Plain Craft Launcher 2\PCL.ThemePort.vbproj',
    'upstream\MeloongCore\Shared\MeloongCore.csproj',
    'upstream\MeloongCore\Wpf\MeloongCore.Wpf.csproj',
    'upstream\MeloongCore\Tests\MeloongCore.Tests.csproj',
    'upstream\ThemePort.Tests\ThemePort.Tests.csproj',
    'official-port\Patcher\Patcher.csproj',
    'official-port\ServiceComposer\ServiceComposer.csproj',
    'official-port\Runtime\ThemePort.Runtime.csproj',
    'official-port\Bootstrap\ThemePort.Bootstrap.csproj',
    'official-port\Features.Tests\Features.Tests.csproj',
    'official-port\Terracotta.Tests\Terracotta.Tests.vbproj',
    'official-port\Lolia.Tests\AccountTests\AccountTests.vbproj',
    'official-port\Lolia.Tests\WorkerTests\WorkerTests.vbproj',
    'official-port\Standalone.Tests\Standalone.Tests.csproj',
    'official-port\Tests\Tests.csproj',
    'official-port\Skins.Tests\Skins.Tests.csproj'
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
