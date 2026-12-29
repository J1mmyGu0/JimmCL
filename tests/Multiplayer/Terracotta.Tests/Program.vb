' Build with dotnet build tests/Multiplayer/Terracotta.Tests -c Release.
' The default run is offline. On Windows, pass --pair to use official Terracotta, its public
' nodes and two isolated helpers with a loopback-only Minecraft status fixture.
Imports System.Net.Sockets

Public Module Program
    Public Function Main(args As String()) As Integer
        If Not OperatingSystem.IsWindows() AndAlso (args.Contains("--pair") OrElse args.Contains("--guest")) Then
            Console.Error.WriteLine("The optional paired worker check requires Windows.")
            Return 2
        End If
        DesktopAdapter.Data = AppContext.BaseDirectory
        DesktopAdapter.Language = Function() "zh-CN"
        DesktopAdapter.StopUnixRoom = Sub()
                                      End Sub
        Try
            Require(NormalizeCode("invite u/ynze-u61d-22O6-hxrg") = "U/YNZE-U61D-2206-HXRG", "Embedded invitation and O/0 normalization")
            Require(NormalizeCode("U/YNZE-U61D-2206-HXR0") Is Nothing, "Malformed invitation rejected")
            Require(NormalizeCode("U/YNZE-U61D-2206-HXR0 invite U/YNZE-U61D-2206-HXRG") = "U/YNZE-U61D-2206-HXRG", "Second valid invitation found")
            Dim canceled = HostAsync("Test", cancellation:=New CancellationToken(True))
            Require(canceled.IsCanceled, "Pre-cancellation avoids network operations")
            Require(JoinAsync("U/YNZE-U61D-2206-HXRG", "Test", cancellation:=New CancellationToken(True)).IsCanceled, "Pre-cancelled guest")
            Require(PollAsync().GetAwaiter().GetResult().State = "waiting", "No worker started")
            If args.Contains("--pair") Then TestHost()
            If args.Contains("--guest") Then TestGuest()
            Return 0
        Catch ex As Exception
            ' Do not emit connection URLs or invitations.
            Console.Error.WriteLine(ex.GetBaseException().GetType().Name)
            Return 1
        Finally
            TerracottaIntegration.Shutdown()
        End Try
    End Function

    Private Sub Require(value As Boolean, description As String)
        Console.WriteLine(If(value, "PASS ", "FAIL ") & description)
        If Not value Then Throw New InvalidOperationException(description)
    End Sub

    Private Function WaitForRoom(state As RoomState, desired As String) As RoomState
        Dim watch = Stopwatch.StartNew()
        While state.State <> desired AndAlso state.State <> "exception" AndAlso watch.Elapsed.TotalSeconds < 45
            Thread.Sleep(500)
            state = PollAsync().GetAwaiter().GetResult()
        End While
        Require(state.State = desired, "Expected " & desired & ", received " & state.State)
        Return state
    End Function

    Private Sub TestHost()
        Dim fixture As New TcpListener(IPAddress.Loopback, 0)
        fixture.Start()
        Try
            Dim port = DirectCast(fixture.LocalEndpoint, IPEndPoint).Port
            ThreadPool.QueueUserWorkItem(Sub(unused) AnswerPings(fixture))
            Dim state = WaitForRoom(HostAsync("TestHost", port:=port).GetAwaiter().GetResult(), "host-ok")
            Require(NormalizeCode(state.Room) IsNot Nothing AndAlso state.Players.Contains("TestHost"), "Room code and player profile")
            Using current = Process.GetCurrentProcess()
                Dim info As New ProcessStartInfo(current.MainModule.FileName, "--guest") With {
                    .UseShellExecute = False, .RedirectStandardInput = True, .CreateNoWindow = True
                }
                Using guest = Process.Start(info)
                    guest.StandardInput.WriteLine(state.Room)
                    guest.StandardInput.Close()
                    Require(guest.WaitForExit(85000) AndAlso guest.ExitCode = 0, "Guest joined and verified status forwarding")
                End Using
            End Using
            LeaveAsync().GetAwaiter().GetResult()
            Require(PollAsync().GetAwaiter().GetResult().State = "waiting", "Room closed")
            Require(HostAsync("").GetAwaiter().GetResult().State = "host-scanning", "Automatic LAN discovery started")
        Finally
            fixture.Stop()
        End Try
    End Sub

    Private Sub AnswerPings(fixture As TcpListener)
        Try
            Do
                Using client = fixture.AcceptTcpClient()
                    client.ReceiveTimeout = 3000
                    Using stream = client.GetStream()
                        If stream.ReadByte() = &HFE Then stream.WriteByte(&HFF)
                    End Using
                End Using
            Loop
        Catch ex As Exception When TypeOf ex Is SocketException OrElse TypeOf ex Is ObjectDisposedException OrElse TypeOf ex Is IOException
            ' The listener is stopped after the guest leaves.
        End Try
    End Sub

    Private Sub TestGuest()
        Dim code = Console.ReadLine()
        Dim state = WaitForRoom(JoinAsync(code, "TestGuest").GetAwaiter().GetResult(), "guest-ok")
        Dim parts = state.Address.Split(":"c)
        Require(parts(0) = "127.0.0.1", "Loopback direct-connect address")
        Dim port = If(parts.Length = 1, 25565, Integer.Parse(parts(1)))
        Using game As New TcpClient With {.ReceiveTimeout = 5000}
            game.Connect(IPAddress.Loopback, port)
            Using stream = game.GetStream()
                stream.WriteByte(&HFE)
                Require(stream.ReadByte() = &HFF, "Forwarded Minecraft status response")
            End Using
        End Using
    End Sub
End Module
