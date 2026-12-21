# Run with Windows PowerShell 5.1 and a JDK (no game, account, Minecraft EULA or network needed).
param(
    [Parameter(Mandatory=$true)][string]$Launcher,
    [Parameter(Mandatory=$true)][string]$Jdk
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http,PresentationFramework,System.IO.Compression
# The reflection host does not run App.Main's embedded dependency resolver.
$upstream = Join-Path $PSScriptRoot '..\..\upstream'
foreach ($dependency in 'Plain Craft Launcher 2\Resources\Newtonsoft.Json.dll','MeloongCore\Shared\bin\MeloongCore.dll','MeloongCore\Wpf\bin\MeloongCore.Wpf.dll','PCLCS\bin\PCLCS.dll') {
    [void][Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath (Join-Path $upstream $dependency)).Path)
}
$launcherAssembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Launcher).Path)
$storeType = $launcherAssembly.GetType('PCL.JimmServerStore', $true)
$profileType = $storeType.GetNestedType('Profile')
$private = [Reflection.BindingFlags]'Instance,NonPublic'
$jdkRoot = (Resolve-Path -LiteralPath $Jdk).Path
$java = Join-Path $jdkRoot 'bin\java.exe'
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$sandbox = [IO.Path]::Combine($tempRoot, ('JimmCL-server-fixture-' + [guid]::NewGuid().ToString('N')))
$store = [Activator]::CreateInstance($storeType, [object[]]@($sandbox))
$sessionType = $storeType.GetNestedType('Session', [Reflection.BindingFlags]::NonPublic)
$profiles = $storeType.GetField('Sessions', $private).GetValue($store)
# The event runs on a worker thread with no PowerShell runspace.
$ended = [Collections.Concurrent.ConcurrentQueue[string]]::new()
$endedEvent = $storeType.GetEvent('ServerEnded')
$handler = [Delegate]::CreateDelegate($endedEvent.EventHandlerType, $ended, $ended.GetType().GetMethod('Enqueue'))
$endedEvent.AddEventHandler($store, $handler)
$encoding = [Text.UTF8Encoding]::new($false)
function Assert-Fixture([bool]$Passed, [string]$Message) {
    if (!$Passed) { throw $Message }
    Write-Output "PASS: $Message"
}
function Assert-Ended($Profile, [string]$Reason) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($ended.IsEmpty -and $timer.Elapsed.TotalSeconds -lt 5) { Start-Sleep -Milliseconds 25 }
    $id = ''
    Assert-Fixture ($ended.TryDequeue([ref]$id) -and $id -eq $Profile.Id -and $ended.IsEmpty -and !$store.IsRunning($Profile)) "ServerEnded on $Reason"
}
function New-PluginFixture([string]$Name, [string]$Core) {
    $preset = [Activator]::CreateInstance($profileType)
    $preset.Id = [guid]::NewGuid().ToString('N')
    $preset.Name = $Name
    $preset.Core = $Core
    $preset.Version = $item.Version
    $preset.MemoryMb = 512
    $dir = $store.Folder($preset)
    [void][IO.Directory]::CreateDirectory($dir)
    [IO.File]::WriteAllText((Join-Path $dir 'jimmcl-server.json'), ($preset | ConvertTo-Json), $encoding)
    [IO.File]::Copy((Join-Path $work 'fixture.jar'), (Join-Path $dir 'fixture.jar'))
    return $preset
}
function Assert-PluginTarget($Expected, [string]$Reason) {
    # A different instance simulates opening the resource page after restarting JimmCL.
    $downloads = [Activator]::CreateInstance($storeType, [object[]]@($sandbox))
    $name = $null
    $actual = $downloads.PluginDownloadFolder([ref]$name)
    if ($null -eq $Expected) {
        Assert-Fixture (!$actual -and !$name) $Reason
    } else {
        $wanted = Join-Path ($store.Folder($Expected)) 'plugins'
        Assert-Fixture ($actual -eq $wanted -and $name -eq $Expected.Name -and [IO.Directory]::Exists($wanted)) $Reason
    }
}
function Start-Fixture($Profile) {
    # Test only the process/console layer. No EULA file and no real server binary.
    $guard = $storeType.GetMethod('Lease',$private).Invoke($store, @($Profile))
    $session = [Activator]::CreateInstance($sessionType, $true)
    $profiles[$Profile.Id] = $session
    $work = $store.Folder($Profile)
    try {
        $storeType.GetMethod('Launch',$private).Invoke($store, @($Profile, [string]$work, [string]$java, '-jar fixture.jar', $session, $guard))
    } catch {
        $guard.Dispose()
        $session.Finished.Set()
        throw
    }
    $limit = [Diagnostics.Stopwatch]::StartNew()
    while (!$store.IsReady($Profile) -and $store.IsRunning($Profile) -and $limit.Elapsed.TotalSeconds -lt 12) {
        Start-Sleep -Milliseconds 50
    }
    Assert-Fixture ($store.IsReady($Profile)) ('Console ready: ' + $store.LogText($Profile))
}
try {
    [void][IO.Directory]::CreateDirectory($sandbox)
    $item = [Activator]::CreateInstance($profileType)
    $item.Id = [guid]::NewGuid().ToString('N')
    $item.Name = 'Local test'
    $item.Version = '26.3'
    $item.MemoryMb = 512
    $item.Port = $store.FindAvailablePort()
    $item.Motd = 'JimmCL \' + [char]0x4e2d
    $rejected = $false
    try { $store.Create($item, $false) } catch { $rejected = $_.Exception.GetBaseException() -is [InvalidOperationException] }
    Assert-Fixture ($rejected -and @(Get-ChildItem -LiteralPath $sandbox -Force).Count -eq 0) 'Missing consent creates no files'
    $work = $store.Folder($item)
    [void][IO.Directory]::CreateDirectory($work)
    $oldProfile = $item | Select-Object -Property * -ExcludeProperty UseLolia | ConvertTo-Json
    [IO.File]::WriteAllText((Join-Path $work 'jimmcl-server.json'), $oldProfile, $encoding)
    Assert-Fixture ($store.ListServers()[0].UseLolia -eq $false) 'Existing profiles default to Terracotta'
    $item.UseLolia = $true
    [IO.File]::WriteAllText((Join-Path $work 'server.properties'), "level-seed=9876" + [Environment]::NewLine + "motd=old", $encoding)
    $store.Save($item)
    Assert-Fixture ($store.ListServers()[0].UseLolia -eq $true) 'Lolia preference survives reloading'
    $properties = [IO.File]::ReadAllLines((Join-Path $work 'server.properties'))
    Assert-Fixture ($properties -contains 'level-seed=9876' -and $properties -contains 'motd=JimmCL\u0020\u005c\u4e2d' -and $properties -notcontains 'motd=old') 'Save preserves world settings and escapes MOTD'
    Assert-Fixture ($properties -contains 'server-ip=127.0.0.1' -and $properties -contains 'online-mode=true' -and $properties -contains 'enable-status=true') 'Loopback, status and authentication settings'
    Assert-Fixture ($store.ListServers().Count -eq 1 -and $store.FindAvailablePort($item.Port) -ne $item.Port) 'Persisted profile and port reservation'
    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
    $listener.Start()
    try {
        $item.Port = $listener.LocalEndpoint.Port
        $blocked = $false
        try { $store.Save($item) } catch { $blocked = $_.Exception.GetBaseException() -is [IO.IOException] }
        Assert-Fixture $blocked 'Reject port in use'
    } finally { $listener.Stop() }
    $item = $store.ListServers()[0]
    $source = @'
import java.io.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.*;
class ServerFixture {
    public static void main(String[] args) throws Exception {
        BufferedReader reader = new BufferedReader(new InputStreamReader(System.in, StandardCharsets.UTF_8));
        System.out.println("[Server thread/INFO]: Done (0.01s)! For help, type \"help\"");
        for (String cmd; (cmd = reader.readLine()) != null;) {
            if (cmd.equals("fixture-crash")) System.exit(17);
            if (cmd.equals("stop")) {
                Files.write(Paths.get("fixture-save"), "saved".getBytes(StandardCharsets.UTF_8));
                System.out.println("SAVED");
                return;
            }
            System.out.println("GOT:" + cmd);
        }
    }
}
'@
    [IO.File]::WriteAllText((Join-Path $work 'ServerFixture.java'),$source,$encoding)
    & (Join-Path $jdkRoot 'bin\javac.exe') '-J-XX:ActiveProcessorCount=1' (Join-Path $work 'ServerFixture.java')
    if ($LASTEXITCODE) { throw 'javac failed' }
    & (Join-Path $jdkRoot 'bin\jar.exe') '-J-XX:ActiveProcessorCount=1' cfe (Join-Path $work 'fixture.jar') ServerFixture -C $work ServerFixture.class
    if ($LASTEXITCODE) { throw 'jar failed' }
    # Reproduce the .NET Framework redirected-input preamble even on a non-UTF-8 machine.
    $originalEncoding = [Console]::InputEncoding
    try {
        [Console]::InputEncoding = [Text.UTF8Encoding]::new($true)
        Start-Fixture $item
        Assert-Fixture ([Console]::InputEncoding.GetPreamble().Length -eq 3) 'Parent input encoding restored after start'
    } finally { [Console]::InputEncoding = $originalEncoding }
    $blocked = $false
    try { $store.Archive($item) } catch { $blocked = $_.Exception.GetBaseException() -is [IO.IOException] }
    Assert-Fixture $blocked 'Active folder stays put'
    $cmd = 'say ' + [char]0x4e2d
    $store.SendCommand($item, '/' + $cmd)
    $store.StopServer($item)
    Assert-Fixture ($store.StopAll(10000) -and !$store.IsRunning($item)) 'Graceful asynchronous stop'
    Assert-Ended $item 'normal stop'
    $output = $store.LogText($item)
    Assert-Fixture ($output.Contains('SAVED')) 'Final console output drained on stop'
    Assert-Fixture ($output.Contains("GOT:$cmd")) 'UTF-8 command round trip'
    Start-Fixture $item
    $store.SendCommand($item, 'fixture-crash')
    Assert-Ended $item 'abnormal process exit'
    try {
        [Console]::InputEncoding = [Text.UTF8Encoding]::new($true)
        Start-Fixture $item
    } finally { [Console]::InputEncoding = $originalEncoding }
    Assert-Fixture ($store.StopAll(10000) -and !$store.IsRunning($item)) 'Restart and exit wait for shutdown'
    Assert-Ended $item 'shutdown'
    Assert-Fixture ($store.LogText($item).Contains('SAVED')) 'First command stop reaches Java without a BOM'
    $paper = New-PluginFixture 'Paper A' 'Paper'
    $other = New-PluginFixture 'Paper B' 'Paper'
    $custom = New-PluginFixture 'Custom C' 'Custom'
    $plugin = [Activator]::CreateInstance($launcherAssembly.GetType('PCL.ResourceVersion', $true))
    $plugin.ResourceType = 'Plugin'
    $plugin.GameVersions = [Collections.Generic.List[string]]::new()
    $plugin.GameVersions.Add($paper.Version)
    $plugin.PluginLoaders.Add('spigot')
    $supports = $launcherAssembly.GetType('PCL.PageDownloadResourceDetail', $true).GetMethod('SupportsPluginServer', [Reflection.BindingFlags]'Static,NonPublic')
    Assert-Fixture ($store.PluginServers().Count -eq 2 -and $supports.Invoke($null,@($plugin,$paper))) 'Picker includes unstarted Paper with compatible Spigot file'
    Assert-Fixture (!$supports.Invoke($null,@($plugin,$item))) 'Picker rejects Vanilla'
    $plugin.PluginLoaders[0] = 'folia'
    Assert-Fixture (!$supports.Invoke($null,@($plugin,$paper))) 'Picker excludes Folia-only plugin from Paper'
    $plugin.PluginLoaders[0] = 'paper'
    $plugin.GameVersions[0] = '1.20.1'
    Assert-Fixture (!$supports.Invoke($null,@($plugin,$paper))) 'Picker rejects mismatched game version'
    Assert-PluginTarget $null 'Vanilla and never started servers have no plugin target'
    Start-Fixture $paper
    [void]$store.StopAll(10000)
    Assert-Ended $paper 'first Paper server'
    $paper.Name = 'Renamed'
    $store.Save($paper)
    Assert-PluginTarget $paper 'Reload and rename preserve successful Paper start and create plugins'
    $failed = $false
    try { $store.Start($other) } catch { $failed = $true }
    Assert-Fixture $failed 'Missing EULA blocks second server before launch'
    Assert-PluginTarget $paper 'Failed start does not redirect plugin downloads'
    Start-Fixture $other
    [void]$store.StopAll(10000)
    Assert-Ended $other 'second Paper server'
    $store.Save($paper)
    Assert-PluginTarget $other 'Starting another server switches target even when the first is edited'
    Assert-Fixture ($store.PluginServers()[0].Id -eq $other.Id) 'Most recently started compatible server comes first'
    Start-Fixture $custom
    [void]$store.StopAll(10000)
    Assert-Ended $custom 'custom server'
    Assert-PluginTarget $other 'Custom server without plugins is skipped'
    [void][IO.Directory]::CreateDirectory((Join-Path ($store.Folder($custom)) 'plugins'))
    Assert-PluginTarget $custom 'Custom server with existing plugins is supported'
    [void]$store.Archive($custom)
    [void]$store.Archive($other)
    Assert-PluginTarget $paper 'Archived servers are excluded'
    [void]$store.Archive($paper)
    Assert-PluginTarget $null 'Removing all plugin servers restores manual choice'
    Assert-Fixture (![IO.Directory]::Exists((Join-Path $work 'plugins')) -and ![IO.Directory]::Exists($store.Folder($other))) 'No bogus Vanilla or archived folders'
    $archive = $store.Archive($item)
    Assert-Fixture ((Test-Path -LiteralPath (Join-Path $archive 'fixture-save')) -and !$store.ListServers().Count) 'Archive preserves saved data'
} finally {
    $done = $store.StopAll(10000)
    $endedEvent.RemoveEventHandler($store, $handler)
    $full = [IO.Path]::GetFullPath($sandbox)
    if ($done -and $full.StartsWith($tempRoot,[StringComparison]::OrdinalIgnoreCase) -and [IO.Path]::GetFileName($full) -match '^JimmCL-server-fixture-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $full -Recurse -Force -ErrorAction SilentlyContinue
    }
}
