# Windows PowerShell 5.1, JDK 21. No Minecraft files, network, port, or EULA required.
param(
    [Parameter(Mandatory=$true)][string]$Launcher,
    [Parameter(Mandatory=$true)][string]$Jdk,
    [ValidateSet('Immediate','Downloading','NearReady','Ready','Shutdown','ShutdownDownloading')]
    [string[]]$Scenario = @('Immediate','Downloading','NearReady','Ready','Shutdown','ShutdownDownloading')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http,PresentationFramework,System.IO.Compression
$upstream = Join-Path $PSScriptRoot '..\..\upstream'
foreach ($dependency in 'Plain Craft Launcher 2\Resources\Newtonsoft.Json.dll','MeloongCore\Shared\bin\MeloongCore.dll','MeloongCore\Wpf\bin\MeloongCore.Wpf.dll','PCLCS\bin\PCLCS.dll') {
    [void][Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath (Join-Path $upstream $dependency)).Path)
}
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Launcher).Path)
$storeType = $assembly.GetType('PCL.JimmServerStore', $true)
$private = [Reflection.BindingFlags]'Instance,NonPublic'
$sessionType = $storeType.GetNestedType('Session', [Reflection.BindingFlags]::NonPublic)
$launch = $storeType.GetMethod('Launch', $private)
$lease = $storeType.GetMethod('Lease', $private)
$jdkRoot = (Resolve-Path -LiteralPath $Jdk).Path
$java = Join-Path $jdkRoot 'bin\java.exe'
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$sandbox = [IO.Path]::Combine($tempRoot, ('JimmCL-rapid-stop-' + [guid]::NewGuid().ToString('N')))
$store = [Activator]::CreateInstance($storeType, [object[]]@($sandbox))
$sessions = $storeType.GetField('Sessions', $private).GetValue($store)
$profile = [Activator]::CreateInstance($storeType.GetNestedType('Profile'))
$profile.Id = [guid]::NewGuid().ToString('N')
$profile.Name = 'Rapid stop fixture'
$profile.Core = 'Paper'
$profile.Version = '26.3'
$profile.MemoryMb = 512
$work = $store.Folder($profile)
# ServerEnded is delivered from a worker with no PowerShell runspace.
$ended = [Collections.Concurrent.ConcurrentQueue[string]]::new()
$eventInfo = $storeType.GetEvent('ServerEnded')
$handler = [Delegate]::CreateDelegate($eventInfo.EventHandlerType, $ended, $ended.GetType().GetMethod('Enqueue'))
$eventInfo.AddEventHandler($store, $handler)

$source = @'
import java.io.*;
import java.nio.file.*;
class RapidStopFixture {
    public static void main(String[] args) throws Exception {
        // A failed or interrupted test host must not leave this fixture running.
        Thread watchdog = new Thread(() -> {
            try { Thread.sleep(25000); } catch (InterruptedException ignored) {}
            Runtime.getRuntime().halt(90);
        });
        watchdog.setDaemon(true);
        watchdog.start();
        String mode = args[0];
        System.out.println("Downloading mojang_26.3.jar");
        if (mode.equals("Immediate") || mode.endsWith("Downloading")) {
            Thread.sleep(20000); // Paperclip has no console command loop yet.
            System.exit(91);
        }
        BufferedReader in = new BufferedReader(new InputStreamReader(System.in));
        if (mode.equals("NearReady")) {
            while (!Files.exists(Path.of("finish-bootstrap"))) Thread.sleep(10);
            Thread.sleep(350);
            while (in.ready()) System.out.println("IGNORED:" + in.readLine());
        }
        System.out.println("[Server thread/INFO]: Done (0.01s)! For help, type \"help\"");
        if (!"stop".equals(in.readLine())) System.exit(92);
        System.out.println("STOP RECEIVED");
        // A world save may take longer than the bootstrap cancellation grace period.
        if (!mode.equals("Shutdown")) Thread.sleep(2800);
        if (in.ready()) System.exit(93);
        Files.writeString(Path.of("saved"), mode);
        System.out.println("SAVED");
    }
}
'@

function Test-RapidStop([string]$Mode) {
    $download = $Mode -like '*Downloading'
    $graceful = !$download -and $Mode -ne 'Immediate'
    $timeout = if ($graceful) { 8000 } else { 5000 }
    $saved = Join-Path $work 'saved'
    $release = Join-Path $work 'finish-bootstrap'
    [IO.File]::Delete($saved)
    [IO.File]::Delete($release)
    # Reuse the profile and directory to detect leaked leases on restart.
    $session = [Activator]::CreateInstance($sessionType, $true)
    $guard = $lease.Invoke($store, @($profile))
    $sessions[$profile.Id] = $session
    $observer = $null
    try {
        $arguments = "-XX:ActiveProcessorCount=1 -cp . RapidStopFixture $Mode"
        $launch.Invoke($store, @($profile, [string]$work, [string]$java, $arguments, $session, $guard))
        # Pin a separate handle to this exact child before the launcher's waiter disposes it.
        $observer = [Diagnostics.Process]::GetProcessById($session.Child.Id)
        [void]$observer.Handle
        if ($Mode -ne 'Immediate') {
            $startup = [Diagnostics.Stopwatch]::StartNew()
            do {
                $atStage = if ($download -or $Mode -eq 'NearReady') {
                    $store.LogText($profile).Contains('Downloading mojang_26.3.jar') -and !$store.IsReady($profile)
                } else { $store.IsReady($profile) }
                if ($atStage) { break }
                if ($observer.HasExited -or $startup.ElapsedMilliseconds -gt 8000) { throw 'Missing startup stage' }
                Start-Sleep -Milliseconds 20
            } while ($true)
        }
        $timer = [Diagnostics.Stopwatch]::StartNew()
        if ($Mode -like 'Shutdown*') {
            if (!$store.StopAll($timeout)) { throw 'StopAll timed out' }
        } else {
            $store.StopServer($profile)
            $store.StopServer($profile)
            if ($timer.ElapsedMilliseconds -gt 1000) { throw 'StopServer blocked its caller' }
            if ($Mode -eq 'NearReady') { [IO.File]::WriteAllText($release, 'go') }
        }
        if (!$session.Finished.Wait([Math]::Max(0, $timeout - [int]$timer.ElapsedMilliseconds))) {
            throw "Still running after $timeout ms (stopping=$($store.IsStopping($profile)))"
        }
        $elapsed = $timer.ElapsedMilliseconds
        if (!$observer.HasExited -or $store.IsRunning($profile) -or $store.IsStopping($profile) -or $store.IsReady($profile)) {
            throw 'Process or session still active after Finished'
        }
        $id = ''
        for ($i = 0; $i -lt 100 -and $ended.IsEmpty; $i++) { Start-Sleep -Milliseconds 10 }
        if (!$ended.TryDequeue([ref]$id) -or $id -ne $profile.Id -or !$ended.IsEmpty) { throw 'Expected one ServerEnded' }
        if ($graceful) {
            if ($observer.ExitCode -ne 0 -or !$store.LogText($profile).Contains('SAVED') -or [IO.File]::ReadAllText($saved) -ne $Mode) {
                throw "Graceful stop lost or duplicated (exit code $($observer.ExitCode))"
            }
        } elseif ([IO.File]::Exists($saved) -or $store.LogText($profile).Contains('Done (')) {
            throw 'Fixture advanced past bootstrap'
        }
        Write-Output "PASS: $Mode ($elapsed ms, PID $($observer.Id) exited)"
    } catch {
        throw "$Mode failed. $($_.Exception.Message) Console: $($store.LogText($profile))"
    } finally {
        # Never enumerate or terminate unrelated Java processes, even on a timeout.
        try {
            $child = if ($observer) { $observer } else { $session.Child }
            if ($child -and !$child.HasExited) {
                try { $child.Kill() } catch { if (!$child.HasExited) { throw } }
                if (!$child.WaitForExit(3000)) { throw "Fixture PID $($child.Id) did not exit" }
                Write-Output "Cleanup: fixture PID $($child.Id) exited"
            }
            if ($child -and !$session.Finished.Wait(3000)) { throw 'Launcher waiter did not finish' }
        } finally {
            if ($observer) { $observer.Dispose() }
            $guard.Dispose()
        }
    }
}

try {
    [void][IO.Directory]::CreateDirectory($work)
    $file = Join-Path $work 'RapidStopFixture.java'
    [IO.File]::WriteAllText($file, $source, [Text.UTF8Encoding]::new($false))
    & (Join-Path $jdkRoot 'bin\javac.exe') '-J-XX:ActiveProcessorCount=1' $file
    if ($LASTEXITCODE) { throw 'javac failed' }
    foreach ($mode in $Scenario) { Test-RapidStop $mode }
} finally {
    $eventInfo.RemoveEventHandler($store, $handler)
    $full = [IO.Path]::GetFullPath($sandbox)
    if ([IO.Path]::GetDirectoryName($full) -eq $tempRoot.TrimEnd('\') -and [IO.Path]::GetFileName($full) -match '^JimmCL-rapid-stop-[a-f0-9]{32}$' -and [IO.Directory]::Exists($full)) {
        Remove-Item -LiteralPath $full -Recurse -Force
    }
}
