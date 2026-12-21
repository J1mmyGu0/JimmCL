# Windows PowerShell 5.1. The injected handler never opens a socket.
param([Parameter(Mandatory=$true)][string]$Launcher)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http,PresentationFramework,System.IO.Compression,System.IO.Compression.FileSystem
Add-Type -ReferencedAssemblies 'System.Net.Http.dll' -TypeDefinition @'
using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

public sealed class PaperCacheHandler : HttpMessageHandler {
    public string Mode, Url;
    public byte[] Payload;
    public CancellationTokenSource Stop = new CancellationTokenSource();
    public int Calls;
    public bool Stalled;

    // Trigger cancellation only after entering the requested stage. Bound even a broken reader.
    private async Task Stall(CancellationToken token) {
        Stalled = true;
        Stop.CancelAfter(100);
        await Task.Delay(4000, token).ConfigureAwait(false);
        throw new TimeoutException("The download ignored cancellation");
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) {
        Calls++;
        Url = request.RequestUri.AbsoluteUri;
        if (Mode == "Headers") await Stall(token).ConfigureAwait(false);
        var reply = new HttpResponseMessage();
        reply.Content = Mode == "Body" ? (HttpContent)new StreamContent(new PartialStream(this))
                                       : new ByteArrayContent(Payload);
        reply.Content.Headers.ContentLength = Payload.Length;
        return reply;
    }

    private sealed class PartialStream : Stream {
        private readonly PaperCacheHandler owner;
        private int sent;
        public PartialStream(PaperCacheHandler owner) { this.owner = owner; }
        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token) {
            if (sent > 0) await owner.Stall(token).ConfigureAwait(false);
            sent = Math.Min(count, owner.Payload.Length / 2);
            Array.Copy(owner.Payload, 0, buffer, offset, sent);
            return sent;
        }
        public override int Read(byte[] buffer, int offset, int count) {
            return ReadAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();
        }
        public override bool CanRead { get { return true; } }
        public override bool CanSeek { get { return false; } }
        public override bool CanWrite { get { return false; } }
        public override long Length { get { throw new NotSupportedException(); } }
        public override long Position { get { return sent; } set { throw new NotSupportedException(); } }
        public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
        public override void SetLength(long value) { throw new NotSupportedException(); }
        public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
        public override void Flush() {}
    }
}
'@

$upstream = Join-Path $PSScriptRoot '..\..\upstream'
foreach ($dependency in 'Plain Craft Launcher 2\Resources\Newtonsoft.Json.dll','MeloongCore\Shared\bin\MeloongCore.dll','MeloongCore\Wpf\bin\MeloongCore.Wpf.dll','PCLCS\bin\PCLCS.dll') {
    [void][Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath (Join-Path $upstream $dependency)).Path)
}
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Launcher).Path)
$prepare = $assembly.GetType('PCL.JimmServerStore', $true).GetMethod('PreparePaper', [Reflection.BindingFlags]'Static,NonPublic')
if (!$prepare) { throw 'Launcher does not contain JimmServerStore.PreparePaper' }
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$testId = 'JimmCL-paper-cache-' + [Guid]::NewGuid().ToString('N')
$work = [IO.Path]::Combine($tempRoot, $testId)
$jar = Join-Path $work 'server.jar'
$cache = Join-Path $work 'cache'
$file = Join-Path $cache 'mojang_26.3.jar'
$encoding = [Text.UTF8Encoding]::new($false)
$valid = 'offline server fixture'
$payload = $encoding.GetBytes($valid)
function Get-FixtureHash([Security.Cryptography.HashAlgorithm]$Algorithm) {
    try { return [BitConverter]::ToString($Algorithm.ComputeHash($payload)).Replace('-', '').ToLowerInvariant() }
    finally { $Algorithm.Dispose() }
}
$digest = Get-FixtureHash ([Security.Cryptography.SHA256]::Create())
$objectId = Get-FixtureHash ([Security.Cryptography.SHA1]::Create())
$url = "https://piston-data.mojang.com/v1/objects/$objectId/server.jar"

function Test-PaperCache([string]$Mode, $Expected) {
    $handler = [PaperCacheHandler]::new()
    $handler.Mode = $Mode
    $handler.Payload = $payload
    if ($Mode -eq 'Corrupt') { $handler.Payload = $encoding.GetBytes($valid.ToUpperInvariant()) }
    $client = [Net.Http.HttpClient]::new($handler)
    $failure = $null
    $timer = [Diagnostics.Stopwatch]::StartNew()
    try {
        $prepare.Invoke($null, @($work, '26.3', $client, $handler.Stop.Token, $null))
    } catch {
        $failure = $_.Exception.GetBaseException()
    } finally {
        $timer.Stop()
        $client.Dispose()
        $handler.Stop.Dispose()
    }
    if ($Mode -eq 'Hit') {
        if ($handler.Calls) { throw 'Valid cache triggered a download' }
    } elseif ($handler.Calls -ne 1 -or $handler.Url -cne $url) {
        throw "$Mode expected one request for the fixture URL. Failure $failure"
    }
    if ($Mode -in 'Headers','Body') {
        if (!$handler.Stalled -or $failure -isnot [OperationCanceledException] -or $timer.ElapsedMilliseconds -gt 2500) {
            throw "$Mode did not cancel promptly ($($timer.ElapsedMilliseconds) ms). Failure $failure"
        }
    } elseif ($Mode -eq 'Corrupt') {
        if ($failure -isnot [IO.InvalidDataException] -and $failure -isnot [IO.IOException]) {
            throw "Expected checksum rejection. Failure $failure"
        }
    } elseif ($failure) { throw $failure }
    if ($null -eq $Expected) {
        if ([IO.File]::Exists($file)) { throw "$Mode created a partial cache file" }
    } elseif (![IO.File]::Exists($file) -or [IO.File]::ReadAllText($file) -cne $Expected) {
        throw "$Mode unexpected cache contents"
    }
    $extra = @(Get-ChildItem -LiteralPath $work -Force -Recurse | Where-Object { $_.FullName -notin $jar,$cache,$file })
    if ($extra.Count) { throw "$Mode leaked $($extra.FullName -join ', ')" }
    Write-Output "PASS: $Mode ($($timer.ElapsedMilliseconds) ms)"
}

try {
    [void][IO.Directory]::CreateDirectory($work)
    $zip = [IO.Compression.ZipFile]::Open($jar, [IO.Compression.ZipArchiveMode]::Create)
    try {
        $writer = [IO.StreamWriter]::new($zip.CreateEntry('META-INF/download-context').Open(), $encoding)
        try { $writer.Write($digest + [char]9 + $url + [char]9 + 'mojang_26.3.jar') } finally { $writer.Dispose() }
    } finally { $zip.Dispose() }
    Test-PaperCache 'Headers' $null
    [void][IO.Directory]::CreateDirectory($cache)
    [IO.File]::WriteAllText($file, '', $encoding)
    Test-PaperCache 'Body' ''
    [IO.File]::WriteAllText($file, 'previous', $encoding)
    Test-PaperCache 'Body' 'previous'
    Test-PaperCache 'Corrupt' 'previous'
    Test-PaperCache 'Retry' $valid
    Test-PaperCache 'Hit' $valid
} finally {
    $full = [IO.Path]::GetFullPath($work)
    if ([IO.Path]::GetDirectoryName($full) -eq $tempRoot.TrimEnd('\') -and [IO.Path]::GetFileName($full) -eq $testId -and [IO.Directory]::Exists($full)) {
        Remove-Item -LiteralPath $full -Recurse -Force
    }
}
