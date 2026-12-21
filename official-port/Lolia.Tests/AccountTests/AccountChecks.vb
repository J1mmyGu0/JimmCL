Imports System.Net
Imports System.Net.Http
Imports System.IO
Imports System.Security.Cryptography
Imports System.Text
Imports System.Threading
Imports Newtonsoft.Json.Linq

' The partial test class supplies a fake clock delay and a handler with NO network transport.
Partial Friend NotInheritable Class LoliaAccount
    Private Const TestDevice As String = "{'verification_uri':'https://dash.lolia.link/oauth/device','user_code':'BCDF-GHJK','device_code':'private-test-code','expires_in':900,'interval':5}"
    Private Const TestToken As String = "{'access_token':'oauth2_mock','token_type':'Bearer','scope':'node:read tunnel:read user:read','expires_in':86400}"
    Private Const TestName As String = "12345678abcdef0012345678abcdef00"

    Private Class FakeService
        Inherits HttpMessageHandler
        Implements IProgress(Of String)
        Public ReadOnly Requests As New List(Of String)
        Public ReadOnly Delays As New List(Of Double)
        Public ReadOnly Replies As New Queue(Of HttpResponseMessage)
        Public Code As String

        Public Sub Report(value As String) Implements IProgress(Of String).Report
            Code = value
        End Sub

        Public Function Pause(duration As TimeSpan, cancellation As CancellationToken) As Task
            Delays.Add(duration.TotalSeconds)
            Return Task.CompletedTask
        End Function

        Public Sub Add(json As String, Optional status As Integer = 200)
            Replies.Enqueue(New HttpResponseMessage(CType(status, HttpStatusCode)) With {.Content = New StringContent(json)})
        End Sub

        Protected Overrides Async Function SendAsync(request As HttpRequestMessage, cancellation As CancellationToken) As Task(Of HttpResponseMessage)
            Dim path = request.RequestUri.AbsoluteUri
            Check(path.StartsWith(Api, StringComparison.Ordinal), "origin")
            Dim body As String = ""
            If request.Content IsNot Nothing Then body = WebUtility.UrlDecode(Await request.Content.ReadAsStringAsync())
            Requests.Add(request.Method.Method & " " & path.Substring(Api.Length) & " " & If(request.Headers.Authorization?.ToString(), "") & " " & body)
            Dim reply = Replies.Dequeue()
            If reply Is Nothing Then Throw New TaskCanceledException()
            Return reply
        End Function
    End Class

    Private Shared Sub Check(ok As Boolean, label As String)
        If Not ok Then Throw New Exception(label)
    End Sub

    Private Shared Async Function RejectAsync(Of T As Exception)(operation As Task) As Task
        Try
            Await operation
        Catch ex As Exception
            Check(TypeOf ex Is T AndAlso ex.InnerException Is Nothing AndAlso Not ex.Message.Contains("private"), "exception type / redaction")
            Return
        End Try
        Throw New Exception("expected a failure")
    End Function

    Private Shared Function Fixture(change As String) As JObject
        Dim row = JObject.Parse("{'id':1,'type':'tcp','node_id':1,'local_ip':'127.0.0.1','local_port':25565,'remote_port':30123,'remark':'Mine','name':'" & TestName & "','node_address':'node.example.com','status':'inactive'}")
        row.Merge(JObject.Parse(change))
        Return row
    End Function

    Public Shared Sub Main()
        RunChecksAsync().GetAwaiter().GetResult()
        Console.WriteLine("PASS: offline device grant, polling, paging, filters, ownership, TOML, error handling and cancellation.")
        CheckLocalSessionAsync().GetAwaiter().GetResult()
        Console.WriteLine("PASS: DPAPI save, restart, expiry, offline retry, cancellation, revocation, damaged cache and logout.")
    End Sub

    Private Shared Async Function CheckLocalSessionAsync() As Task
        Dim folder = Path.Combine(Path.GetTempPath(), "JimmCL-Lolia-test-" & Guid.NewGuid().ToString("N"))
        Dim fileName = Path.Combine(folder, "session.dat")
        Dim saved As New LocalSession(folder)
        Dim fake As New FakeService()
        Dim ct = CancellationToken.None
        Try
            Using http As New HttpClient(fake)
                Check((Await saved.RestoreAsync(ct, http)) Is Nothing AndAlso saved.Forget(), "no saved login")
                fake.Add(TestDevice)
                fake.Add(TestToken)
                fake.Add("{'code':200,'data':{'username':'Demo','id':82}}")
                Dim first = Await AuthorizeAsync("mock-app", fake, ct, http, AddressOf fake.Pause)
                Check(saved.TrySave(first) AndAlso saved.Exists(), "save device grant")
                Dim encrypted = File.ReadAllBytes(fileName)
                Check(Not Encoding.UTF8.GetString(encrypted).Contains("oauth2_mock") AndAlso Directory.GetFiles(folder).Length = 1, "only encrypted cache on disk")
                Dim restarted As New LocalSession(folder)
                fake.Add("private", 503)
                Await RejectAsync(Of InvalidOperationException)(restarted.RestoreAsync(ct, http))
                Check(File.ReadAllBytes(fileName).SequenceEqual(encrypted), "temporary API failure preserves cache")
                Dim before = fake.Requests.Count
                Await RejectAsync(Of OperationCanceledException)(restarted.RestoreAsync(New CancellationToken(True), http))
                Check(fake.Requests.Count = before, "cancelled restore made no request")
                fake.Add("{'code':200,'data':{'username':'Updated','id':82,'has_kyc':true}}")
                Dim restored = Await restarted.RestoreAsync(ct, http)
                Check(restored.UserName = "Updated" AndAlso restored._verified AndAlso restored._expires = first._expires, "revalidated identity without extending grant")
                Check(fake.Requests.Count = before + 1 AndAlso fake.Requests.Last() = "GET user/info Bearer oauth2_mock ", "silent restore without device grant")
                Check(restarted.TrySave(restored) AndAlso Directory.GetFiles(folder).Length = 1, "atomic update")
                fake.Add("private", 401)
                Await RejectAsync(Of UnauthorizedAccessException)(restarted.RestoreAsync(ct, http))
                before = fake.Requests.Count
                File.WriteAllBytes(fileName, New Byte() {1, 2, 3})
                Await RejectAsync(Of UnauthorizedAccessException)(restarted.RestoreAsync(ct, http))
                File.WriteAllBytes(fileName, New Byte() {})
                Await RejectAsync(Of UnauthorizedAccessException)(restarted.RestoreAsync(ct, http))
                Dim entropy = Encoding.UTF8.GetBytes("JimmCL/Lolia/v1/" & ClientId & "/" & Scopes)
                Dim stale = Encoding.UTF8.GetBytes(DateTime.UtcNow.AddMinutes(-2).Ticks.ToString(Globalization.CultureInfo.InvariantCulture) & vbLf & "oauth2_mock")
                File.WriteAllBytes(fileName, ProtectedData.Protect(stale, entropy, DataProtectionScope.CurrentUser))
                Await RejectAsync(Of UnauthorizedAccessException)(restarted.RestoreAsync(ct, http))
                Check(fake.Requests.Count = before, "invalid cache makes no request")
                Check(saved.TrySave(first), "replace stale cache")
                Using held As New FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.None)
                    Check(Not restarted.Forget(), "locked cache reports logout failure")
                    Await RejectAsync(Of InvalidOperationException)(restarted.RestoreAsync(ct, http))
                End Using
                Check(restarted.Forget() AndAlso Not saved.Exists() AndAlso (Await saved.RestoreAsync(ct, http)) Is Nothing, "logout removes saved login")
                Check(fake.Requests.Count = before AndAlso fake.Replies.Count = 0, "no silent sign-in after logout")
            End Using
        Finally
            If Directory.Exists(folder) Then
                File.Delete(fileName)
                Directory.Delete(folder)
            End If
        End Try
    End Function

    Private Shared Async Function RunChecksAsync() As Task
        Dim fake As New FakeService()
        Dim ct = CancellationToken.None
        Using http As New HttpClient(fake)
            fake.Add(TestDevice)
            fake.Add("{'error':'authorization_pending'}", 400)
            fake.Add("{'error':'slow_down','interval':12}", 400)
            fake.Add(TestToken)
            fake.Add("{'code':200,'data':{'username':'private@example.com','id':82,'has_kyc':false,'has_qq':true}}")
            Dim account = Await AuthorizeAsync("mock-app", fake, ct, http, AddressOf fake.Pause)
            Check(fake.Code = "BCDF-GHJK" AndAlso account.UserName = "#82", "display")
            Check(fake.Delays.SequenceEqual({5.0, 5.0, 12.0}), "poll backoff")
            Check(fake.Requests.First() = "POST oauth2/device/code  client_id=mock-app&scope=user:read tunnel:read node:read", "public device request")
            Check(fake.Requests(1).StartsWith("POST oauth2/token  ") AndAlso fake.Requests(1).Contains("grant_type=urn:ietf:params:oauth:grant-type:device_code") AndAlso fake.Requests(1).Contains("device_code=private-test-code"), "poll")
            Check(fake.Requests(4) = "GET user/info Bearer oauth2_mock ", "user auth")

            Dim bad As New JArray()
            For Each change In {"{'type':'udp'}", "{'local_ip':'0.0.0.0'}", "{'local_port':25564}", "{'disabled':true}",
                                "{'status':'active'}", "{'status':'disabled'}", "{'remote_port':70000}", "{'name':'other&id=0'}",
                                "{'node_id':2}", "{'node_id':3}", "{'node_id':4}", "{'config':{'proxy_protocol_version':'v2'}}"}
                bad.Add(Fixture(change))
            Next
            fake.Add("{'code':200,'data':{'list':" & bad.ToString() & ",'page':1,'total':13}}")
            fake.Add("{'code':200,'data':{'list':[" & Fixture("{'local_ip':'localhost'}").ToString() & "],'page':2,'total':13}}")
            fake.Add("{'code':200,'data':{'page':1,'total':4,'nodes':[{'id':1,'status':'online','supported_protocols':['tcp']},{'id':2,'status':'offline'},{'id':3,'status':'online','need_kyc':true},{'id':4,'status':'online','supported_protocols':['udp']}]}}")
            Dim available = Await account.ListAsync(25565, ct)
            Dim selected = available.Single()
            Check(fake.Requests(6).StartsWith("GET user/tunnel?page=2&limit=100 Bearer oauth2_mock") AndAlso fake.Requests(7).StartsWith("POST user/nodes Bearer oauth2_mock"), "paging")
            Check(selected.Name = TestName AndAlso selected.Label.Contains("Mine") AndAlso selected.PublicAddress = "node.example.com:30123" AndAlso selected.RemotePort = 30123, "tunnel fields")
            Check(AddressFor("node.example.com@other.example.com", 80) = "" AndAlso AddressFor("127.0.0.1", 80) = "", "invalid hosts")
            Dim other As New Tunnel(New Object(), TestName, "x", 30123, "")
            Await RejectAsync(Of InvalidOperationException)(account.ConfigAsync(other, ct))
            Check(fake.Requests.Count = 8, "other account made no request")

            fake.Add("{'code':200,'data':{'config':'c2VydmVyQWRkciA9ICIxLjIuMy40Igo=','lolia_config':'private'}}")
            Check((Await account.ConfigAsync(selected, ct)) = "serverAddr = ""1.2.3.4""" & vbLf, "standard TOML")
            Check(fake.Requests.Last() = "GET user/frpc/config?tunnel=" & TestName & " Bearer oauth2_mock ", "exact config endpoint")
            fake.Add("{'code':200,'data':{'config':'!private','lolia_config':'YQ=='}}")
            Await RejectAsync(Of InvalidOperationException)(account.ConfigAsync(selected, ct))
            fake.Add("{'code':401,'msg':'private'}")
            Await RejectAsync(Of UnauthorizedAccessException)(account.ListAsync(25565, ct))
            fake.Add("private", 401)
            Await RejectAsync(Of UnauthorizedAccessException)(account.ListAsync(25565, ct))
            fake.Add("private", 302)
            Await RejectAsync(Of InvalidOperationException)(account.ListAsync(25565, ct))
            fake.Add("private")
            Await RejectAsync(Of InvalidOperationException)(account.ListAsync(25565, ct))

            fake.Add(TestDevice)
            fake.Add("{'error':'access_denied','error_description':'private'}", 400)
            Await RejectAsync(Of InvalidOperationException)(AuthorizeAsync("mock-app", fake, ct, http, AddressOf fake.Pause))
            fake.Add(TestDevice)
            fake.Add("{'error':'expired_token'}", 400)
            Await RejectAsync(Of UnauthorizedAccessException)(AuthorizeAsync("mock-app", fake, ct, http, AddressOf fake.Pause))
            fake.Add(TestDevice.Replace("dash.lolia.link", "other.example.com"))
            Await RejectAsync(Of InvalidOperationException)(AuthorizeAsync("mock-app", fake, ct, http, AddressOf fake.Pause))
            Await RejectAsync(Of OperationCanceledException)(AuthorizeAsync("mock-app", fake, New CancellationToken(True), http, AddressOf fake.Pause))
            fake.Add(TestDevice)
            fake.Add(TestToken.Replace("node:read", "tunnel:write"))
            Await RejectAsync(Of InvalidOperationException)(AuthorizeAsync("mock-app", fake, ct, http, AddressOf fake.Pause))
            Dim expiredAccount As New LoliaAccount(http, "oauth2_mock", DateTime.UtcNow.AddSeconds(-5), JObject.Parse("{'username':'user','has_kyc':true}"))
            Dim sent = fake.Requests.Count
            Await RejectAsync(Of UnauthorizedAccessException)(expiredAccount.ListAsync(25565, ct))
            Check(fake.Requests.Count = sent AndAlso fake.Replies.Count = 0, "locally expired token made no request")
            fake.Delays.Clear()
            fake.Add(TestDevice)
            fake.Replies.Enqueue(Nothing)
            fake.Add(TestToken)
            fake.Add("{'code':200,'data':{'username':'Guest','id':83,'has_kyc':false,'has_qq':false}}")
            Dim newcomer = Await AuthorizeAsync("mock-app", fake, ct, http, AddressOf fake.Pause)
            Check(fake.Delays.SequenceEqual({5.0, 10.0}), "connection timeout backoff")
            fake.Add("{'code':200,'data':{'page':1,'total':0,'list':[]}}")
            Check(newcomer.UserName = "Guest" AndAlso (Await newcomer.ListAsync(25565, ct)).Count = 0, "login works without a tunnel or linked QQ")
            fake.Add("private", 403)
            Await RejectAsync(Of InvalidOperationException)(account.ConfigAsync(selected, ct))
        End Using
    End Function
End Class
