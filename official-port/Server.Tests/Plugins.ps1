# Windows PowerShell 5.1. This fixture only reads and writes generated files.
param([Parameter(Mandatory=$true)][string]$Launcher)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Launcher).Path)
$plugins = $assembly.GetType('PCL.JimmServerPlugins', $true)
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$testId = 'JimmCL-plugins-' + [Guid]::NewGuid().ToString('N')
$work = Join-Path $tempRoot $testId
$folder = Join-Path $work 'plugins'

function Assert-PluginResult([bool]$Ok, [string]$Message) {
    if (!$Ok) { throw $Message }
    Write-Output "PASS: $Message"
}
function Assert-PluginRejected([scriptblock]$Action, [string]$Message) {
    $failed = $false
    try { & $Action } catch { $failed = $true }
    Assert-PluginResult $failed $Message
}
function New-PluginJar([string]$Path, [string]$Descriptor, [string]$Yaml) {
    $zip = [IO.Compression.ZipFile]::Open($Path, [IO.Compression.ZipArchiveMode]::Create)
    try {
        $writer = [IO.StreamWriter]::new($zip.CreateEntry($Descriptor).Open())
        try { $writer.Write($Yaml) } finally { $writer.Dispose() }
    } finally { $zip.Dispose() }
}

try {
    [void][IO.Directory]::CreateDirectory($work)
    Assert-PluginResult ($plugins::List($folder).Count -eq 0) 'Missing plugins directory is empty'
    $local = Join-Path $work 'test.jar'
    New-PluginJar $local 'plugin.yml' @'
name: Demo
version: '1.0.0' # version
authors: [Jane, "John"]
description: "Example: #1"
commands:
  name: Ignore
'@
    $plugins::Install($folder, $local)
    $a = $plugins::List($folder)[0]
    Assert-PluginResult ($a.Enabled -and $a.FileName -eq 'test.jar' -and $a.Name -eq 'Demo' -and $a.Version -eq '1.0.0' -and $a.Author -eq 'Jane, John' -and $a.Description -eq 'Example: #1') 'Bukkit metadata and local import'
    Assert-PluginRejected { $plugins::Install($folder, $local) } 'Duplicate import refused'
    $plugins::SetEnabled($folder, $a, $false)
    Assert-PluginResult (!$a.Enabled -and $a.FileName -eq 'test.jar.disabled' -and !$plugins::List($folder)[0].Enabled) 'Disabled file keeps metadata and state'
    Assert-PluginRejected { $plugins::Install($folder, $local) } 'Disabled duplicate refused'
    $target = Join-Path $folder 'test.jar'
    [IO.File]::WriteAllText($target, 'keep')
    Assert-PluginRejected { $plugins::SetEnabled($folder, $a, $true) } 'Enable cannot replace a file'
    Assert-PluginResult ([IO.File]::ReadAllText($target) -eq 'keep') 'Conflicting contents remain intact'
    [IO.File]::Move($target, (Join-Path $folder 'broken.jar'))
    $plugins::SetEnabled($folder, $a, $true)
    Assert-PluginResult ($a.Enabled -and [IO.File]::Exists($target)) 'Re-enable restored original name'
    New-PluginJar (Join-Path $folder 'other.JAR.disabled') 'paper-plugin.yml' @'
name: Paper
authors:
  - One
  - Two
'@
    [IO.File]::WriteAllText((Join-Path $folder 'notes.txt'), 'keep')
    $items = $plugins::List($folder)
    Assert-PluginResult ($items.Count -eq 3 -and $items[0].Name -eq 'broken' -and $items[2].Author -eq 'One, Two' -and !$items[2].Enabled) 'Paper metadata, damaged jar fallback and extension filter'
    $bad = Join-Path $work 'bad.jar'
    New-PluginJar $bad 'nested/plugin.yml' 'name: invalid'
    Assert-PluginRejected { $plugins::Install($folder, $bad) } 'Non-plugin archive refused'
    $large = Join-Path $work 'large.jar'
    New-PluginJar $large 'plugin.yml' ('x' * 150000)
    Assert-PluginRejected { $plugins::Install($folder, $large) } 'Excessive descriptor rejected'
    Assert-PluginResult ([IO.Directory]::GetFiles($folder).Count -eq 4) 'No partial files left behind'
    $a.FileName = '..\test.jar'
    Assert-PluginRejected { $plugins::SetEnabled($folder, $a, $false) } 'Parent path rejected'
    Assert-PluginRejected { $plugins::Remove($folder, $a) } 'Recycle operation rejects parent path'
    Assert-PluginResult ([IO.File]::Exists($local)) 'Source jar untouched'
} finally {
    $resolved = [IO.Path]::GetFullPath($work)
    if ([IO.Path]::GetDirectoryName($resolved) -eq $tempRoot.TrimEnd('\') -and [IO.Path]::GetFileName($resolved) -eq $testId -and [IO.Directory]::Exists($resolved)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
