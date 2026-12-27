Option Strict On
Imports System.Runtime.CompilerServices
Imports System.Security.Cryptography

<Assembly: InternalsVisibleTo("JimmCL")>

' The original launcher and the Avalonia host share one server and room implementation.
Friend Module DesktopAdapter
    Public Property Data As String
    Public Property Language As Func(Of String)
    Public Property ResolveJava As Func(Of Integer, Action(Of String), CancellationToken, String)
    Public Property InstallUnixRoom As Func(Of IProgress(Of String), CancellationToken, String)
    Public Property StartUnixRoom As Action(Of ProcessStartInfo, String, String)
    Public Property StopUnixRoom As Action
    Public Property InstallLolia As Func(Of CancellationToken, Task(Of String))
    Public Property LoliaDigest As Func(Of String)
End Module

Friend Module LauncherPresentation
    Private ReadOnly English As New Lazy(Of JObject)(
        Function()
            Using stream = GetType(DesktopAdapter).Assembly.GetManifestResourceStream("Multiplayer.en.json"),
                  reader As New StreamReader(stream)
                Return JObject.Parse(reader.ReadToEnd())
            End Using
        End Function)

    Public Function CurrentLanguage() As String
        Return DesktopAdapter.Language.Invoke()
    End Function

    Public Function Translate(message As String, language As String) As String
        If language <> "en-US" Then Return message
        Return If(CStr(English.Value(message)), message)
    End Function
End Module

' Only the verified streaming download used by JimmServerStore. No Horizon runtime required.
Friend Module HorizonStore
    Public Sub DownloadVerified(client As HttpClient, url As String, target As String,
                                size As Long, checksum As String, algorithm As String, report As Action(Of Long, Long))
        If size < 1 OrElse size > 1024L * 1024 * 1024 Then Throw New InvalidDataException("Server JAR size")
        Dim part = target & "." & Guid.NewGuid().ToString("N") & ".part"
        Try
            Using timeout As New CancellationTokenSource(TimeSpan.FromSeconds(60)),
                  reply = client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token).GetAwaiter().GetResult(),
                  hash = IncrementalHash.CreateHash(New HashAlgorithmName(algorithm))
                reply.EnsureSuccessStatusCode()
                Using source = reply.Content.ReadAsStream(timeout.Token),
                      output As New FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                    Dim buffer(81919) As Byte
                    Do
                        Dim count = source.ReadAsync(buffer, 0, buffer.Length, timeout.Token).GetAwaiter().GetResult()
                        If count = 0 Then Exit Do
                        If output.Length + count > size Then Throw New InvalidDataException("Server JAR size")
                        output.Write(buffer, 0, count)
                        hash.AppendData(buffer, 0, count)
                        report(output.Length, size)
                        timeout.CancelAfter(TimeSpan.FromSeconds(60))
                    Loop
                    If output.Length <> size OrElse Not Convert.ToHexString(hash.GetHashAndReset()).Equals(checksum, StringComparison.OrdinalIgnoreCase) Then
                        Throw New InvalidDataException("Server JAR " & algorithm)
                    End If
                End Using
            End Using
            File.Move(part, target)
        Finally
            File.Delete(part)
        End Try
    End Sub
End Module
