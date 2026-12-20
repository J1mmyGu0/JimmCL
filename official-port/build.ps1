param([string]$Dotnet='dotnet', [string]$OutputDirectory, [switch]$EmbedBuilderKey, [switch]$ReleaseBuild)
$ErrorActionPreference='Stop'
if ($ReleaseBuild) {
    $EmbedBuilderKey = $true
    if ([string]::IsNullOrWhiteSpace($env:JIMMCL_BUILDER_MOD_BUILD_KEY)) {
        throw 'Release requires the Builder catalog configuration. Use the local release build.'
    }
}
if ($EmbedBuilderKey -and [string]::IsNullOrWhiteSpace($OutputDirectory)) {
    throw 'Set a separate output directory for a build that includes the Builder catalog key.'
}
$root=Split-Path $PSScriptRoot -Parent
Push-Location $root
try {
    $base=Join-Path $root 'official-base'
    if(-not (Test-Path -LiteralPath (Join-Path $base 'Plain Craft Launcher 2.exe'))){
        New-Item -ItemType Directory -Force $base | Out-Null
        Expand-Archive -LiteralPath (Join-Path $root 'upstream\最新正式版.zip') -DestinationPath $base
    }
    & $Dotnet build 'upstream\PCLCS\PCLCS.csproj' -c Release -v:minimal
    if($LASTEXITCODE -ne 0){throw 'Dependency build failed'}
    & $Dotnet build 'upstream\Plain Craft Launcher 2\PCL.ThemePort.vbproj' -c Release -v:minimal
    if($LASTEXITCODE -ne 0){throw 'Original PCL source build failed'}
    & $Dotnet build 'official-port\ServiceComposer\ServiceComposer.csproj' -c Release -v:minimal
    if($LASTEXITCODE -ne 0){throw 'Service configuration composer build failed'}
    $sourceInput=Join-Path $root 'upstream\Plain Craft Launcher 2\bin\ThemePort\net48\Plain Craft Launcher 2.exe'
    $sourceConfigured=Join-Path $root 'official-port\ServiceComposer\bin\Release\net48\SourceWithServices.exe'
    & 'official-port\ServiceComposer\bin\Release\net48\ServiceComposer.exe' (Join-Path $base 'Plain Craft Launcher 2.exe') $sourceInput $sourceConfigured
    if($LASTEXITCODE -ne 0){throw 'Retaining original service configuration failed'}
    & $Dotnet build 'official-port\Runtime\ThemePort.Runtime.csproj' -c Release -v:minimal
    if($LASTEXITCODE -ne 0){throw 'Theme helper build failed'}
    & $Dotnet build 'official-port\Bootstrap\ThemePort.Bootstrap.csproj' -c Release -v:minimal
    if($LASTEXITCODE -ne 0){throw 'Embedded resolver build failed'}
    & $Dotnet build 'official-port\Patcher\Patcher.csproj' -c Release -v:minimal
    if($LASTEXITCODE -ne 0){throw 'Patcher build failed'}
    $delivery=if ($OutputDirectory) { $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory) } else { Join-Path $root '成品\JimmCL' }
    New-Item -ItemType Directory -Force $delivery | Out-Null
    $patchOptions=@('--source')
    if ($EmbedBuilderKey) { $patchOptions+='--embed-builder-key' }
    & $Dotnet 'official-port\Patcher\bin\Release\net10.0\Patcher.dll' $sourceConfigured 'official-port\Runtime\bin\Release\net48\ThemePort.Runtime.dll' 'official-port\Bootstrap\bin\Release\net48\ThemePort.Bootstrap.dll' (Join-Path $delivery 'JimmCL.exe') @patchOptions
    if($LASTEXITCODE -ne 0){throw 'Official binary patch failed'}
    if ($EmbedBuilderKey) {
        $binary = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $delivery 'JimmCL.exe')))
        $stream = $binary.GetManifestResourceStream('JimmCL.BuilderCatalogKey')
        if (!$stream) { throw 'Builder catalog configuration missing from EXE' }
        $reader = [IO.StreamReader]::new($stream)
        try {
            if ($reader.ReadToEnd() -cne $env:JIMMCL_BUILDER_MOD_BUILD_KEY.Trim()) { throw 'Builder catalog configuration mismatch' }
        } finally { $reader.Dispose() }
    }
    Copy-Item -LiteralPath 'upstream\LICENCE' -Destination $delivery -Force
} finally {Pop-Location}

