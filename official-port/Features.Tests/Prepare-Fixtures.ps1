$ErrorActionPreference='Stop'
$workspace=[IO.Path]::GetFullPath((Split-Path (Split-Path $PSScriptRoot -Parent) -Parent))
$fixture=[IO.Path]::GetFullPath((Join-Path $workspace 'evidence/toolbox-junction'))
if(-not $fixture.StartsWith($workspace+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Fixture must remain in workspace'}
New-Item -ItemType Directory -Force -Path (Join-Path $fixture 'root/versions'),(Join-Path $fixture 'outside')|Out-Null
Set-Content -LiteralPath (Join-Path $fixture 'outside/private.log') -Value 'synthetic junction fixture'
$junction=Join-Path $fixture 'root/versions/Junction'
if(-not (Test-Path -LiteralPath $junction)){New-Item -ItemType Junction -Path $junction -Target (Join-Path $fixture 'outside')|Out-Null}
if((Get-Item -LiteralPath $junction).LinkType -ne 'Junction'){throw 'Expected junction fixture'}
Write-Output 'Prepared isolated toolbox junction fixture.'
