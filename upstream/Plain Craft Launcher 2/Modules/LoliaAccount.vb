Option Strict On

Imports System.Globalization
Imports System.Net
Imports System.Net.Http
Imports System.Net.Http.Headers
Imports System.Text
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Threading.Tasks
Imports Newtonsoft.Json.Linq

''' <summary>LoliaFRP public-client device authorization and read-only account access.</summary>
Friend NotInheritable Class LoliaAccount
    ' Public desktop registration. Every server host authorizes their own account.
    Private Const ClientId As String = "6hwjkyvidllu7kmq"
    Private Const Api As String = "https://api.lolia.link/api/v1/"
    Private Const Scopes As String = "user:read tunnel:read node:read"
    Private Const InvalidReply As String = "LoliaFRP 返回的数据无效，请稍后重试。"
    Private Const Expired As String = "LoliaFRP 授权已失效，请重新登录。"
    Private Shared ReadOnly Client As New HttpClient(New HttpClientHandler With {
        .AllowAutoRedirect = False, .UseCookies = False
    }) With {.Timeout = TimeSpan.FromSeconds(20), .MaxResponseContentBufferSize = 2097152}

    Private ReadOnly _http As HttpClient
    Private ReadOnly _access As String
    Private ReadOnly _expires As DateTime
    Private ReadOnly _owner As New Object()
    Private ReadOnly _verified As Boolean
    Public ReadOnly Property UserName As String
    Public ReadOnly Property UserId As Integer
    Friend ReadOnly Property SessionExpiryUtc As DateTime
        Get
            Return _expires
        End Get
    End Property

    Private Sub New(http As HttpClient, access As String, expiresUtc As DateTime, user As JObject)
        _http = http
        _access = access
        _expires = expiresUtc
        _verified = Flag(user, "has_kyc")
        If Flag(user, "is_banned") Then Throw New InvalidOperationException("该 LoliaFRP 账号已停用。")
        UserId = Math.Max(0, Number(user, "id"))
        Dim displayName = DisplayText(Field(user, "username"))
        If displayName = "" OrElse displayName.Contains("@") Then
            If UserId <= 0 Then Throw New InvalidOperationException(InvalidReply)
            displayName = "#" & UserId.ToString(CultureInfo.InvariantCulture)
        End If
        UserName = displayName
    End Sub

    Public NotInheritable Class Tunnel
        Friend ReadOnly Owner As Object
        Public ReadOnly Property Id As Integer
        Public ReadOnly Property NodeId As Integer
        Public ReadOnly Property NodeName As String
        Public ReadOnly Property Name As String
        Public ReadOnly Property Label As String
        Public ReadOnly Property RemotePort As Integer
        Public ReadOnly Property PublicAddress As String

        Friend Sub New(ownerTag As Object, tunnelName As String, description As String, port As Integer, address As String)
            Me.New(ownerTag, tunnelName, description, port, address, 0, 0, "")
        End Sub

        Friend Sub New(ownerTag As Object, tunnelName As String, description As String, port As Integer, address As String,
                       tunnelId As Integer, nodeId As Integer, nodeName As String)
            Owner = ownerTag
            Id = tunnelId
            Me.NodeId = nodeId
            Me.NodeName = nodeName
            Name = tunnelName
            Label = description
            RemotePort = port
            PublicAddress = address
        End Sub
    End Class

    ' https://docs.lolia.link/developers/oauth and https://api-docs.lolia.link/531270068e0
    Public Shared Function LoginAsync(showCode As IProgress(Of String), cancellation As CancellationToken) As Task(Of LoliaAccount)
        Return AuthorizeAsync(ClientId, showCode, cancellation, Client, AddressOf Task.Delay)
    End Function

    Private Shared Async Function AuthorizeAsync(clientId As String, showCode As IProgress(Of String), cancellation As CancellationToken,
                                                  http As HttpClient, wait As Func(Of TimeSpan, CancellationToken, Task)) As Task(Of LoliaAccount)
        cancellation.ThrowIfCancellationRequested()
        If String.IsNullOrWhiteSpace(clientId) OrElse clientId.Length > 256 Then Throw New InvalidOperationException("尚未配置 JimmCL 的 LoliaFRP 应用 ID。")
        Dim form As New Dictionary(Of String, String) From {{"client_id", clientId.Trim()}, {"scope", Scopes}}
        Dim issued = DateTime.UtcNow
        Dim device = Await RequestAsync(http, "oauth2/device/code", Nothing, New FormUrlEncodedContent(form), cancellation).ConfigureAwait(False)
        Dim userCode = Field(device, "user_code")
        Dim deviceCode = Field(device, "device_code")
        Dim lifetime = Number(device, "expires_in")
        Dim seconds = Number(device, "interval")
        If Field(device, "verification_uri") <> "https://dash.lolia.link/oauth/device" OrElse
           Not Regex.IsMatch(userCode, "\A[BCDFGHJKLMNPQRSTVWXZ]{4}-[BCDFGHJKLMNPQRSTVWXZ]{4}\z") OrElse
           deviceCode = "" OrElse deviceCode.Length > 4096 OrElse lifetime <= 0 OrElse lifetime > 900 OrElse seconds <= 0 OrElse seconds > lifetime Then
            Throw New InvalidOperationException(InvalidReply)
        End If
        cancellation.ThrowIfCancellationRequested()
        showCode.Report(userCode)
        Dim deadline = issued.AddSeconds(lifetime)
        form.Remove("scope")
        form.Add("grant_type", "urn:ietf:params:oauth:grant-type:device_code")
        form.Add("device_code", deviceCode)
        ' RFC 8628: wait before the first poll as well as each subsequent poll.
        While DateTime.UtcNow < deadline
            Dim remaining = deadline - DateTime.UtcNow
            If remaining.TotalSeconds < seconds Then
                If remaining > TimeSpan.Zero Then Await wait(remaining, cancellation).ConfigureAwait(False)
                Exit While
            End If
            Await wait(TimeSpan.FromSeconds(seconds), cancellation).ConfigureAwait(False)
            cancellation.ThrowIfCancellationRequested()
            issued = DateTime.UtcNow
            If issued >= deadline Then Exit While
            Dim result As JObject
            Try
                result = Await RequestAsync(http, "oauth2/token", Nothing, New FormUrlEncodedContent(form), cancellation).ConfigureAwait(False)
            Catch ex As TimeoutException
                ' RFC 8628 §3.5: back off on a connection timeout, without extending the device grant.
                seconds = Math.Min(lifetime, seconds * 2)
                Continue While
            End Try
            Select Case Field(result, "error")
                Case "authorization_pending"
                    Continue While
                Case "slow_down"
                    seconds = Math.Min(lifetime, Math.Max(seconds + 5, Number(result, "interval")))
                    Continue While
                Case "access_denied"
                    Throw New InvalidOperationException("已拒绝 LoliaFRP 授权。")
                Case "expired_token", "invalid_grant"
                    Exit While
                Case ""
                    Dim access = Field(result, "access_token")
                    Dim ttl = Number(result, "expires_in")
                    If Not ValidAccessToken(access) OrElse
                       Field(result, "token_type") <> "Bearer" OrElse
                       ttl <= 0 OrElse ttl > 86400 Then Throw New InvalidOperationException(InvalidReply)
                    Dim granted As New HashSet(Of String)(Field(result, "scope").Split({" "c}, StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal)
                    If Not granted.SetEquals(Scopes.Split(" "c)) Then Throw New InvalidOperationException("请仅授予所需的 LoliaFRP 只读权限。")
                    Dim user = Await RequestAsync(http, "user/info", access, Nothing, cancellation).ConfigureAwait(False)
                    Return New LoliaAccount(http, access, issued.AddSeconds(ttl), user)
                Case Else
                    Throw New InvalidOperationException("LoliaFRP 设备授权失败，请重新登录。")
            End Select
        End While
        Throw New UnauthorizedAccessException("LoliaFRP 设备码已过期，请重新登录。")
    End Function

    Private Shared Function ValidAccessToken(access As String) As Boolean
        Return access.Length > 7 AndAlso access.Length <= 4096 AndAlso access.StartsWith("oauth2_", StringComparison.Ordinal) AndAlso
               Not access.Any(Function(c) Char.IsControl(c) OrElse Char.IsWhiteSpace(c))
    End Function

    ' OAuth exchanges are unwrapped. The three read-only resource types use code/msg/data.
    Private Shared Async Function RequestAsync(http As HttpClient, path As String, access As String,
                                              body As HttpContent, cancellation As CancellationToken) As Task(Of JObject)
        Try
            Using request As New HttpRequestMessage(If(body Is Nothing, HttpMethod.Get, HttpMethod.Post), Api & path) With {.Content = body}
                If access IsNot Nothing Then request.Headers.Authorization = New AuthenticationHeaderValue("Bearer", access)
                Using response = Await http.SendAsync(request, cancellation).ConfigureAwait(False)
                    cancellation.ThrowIfCancellationRequested()
                    Dim status = CInt(response.StatusCode)
                    If status = 401 Then Throw New UnauthorizedAccessException()
                    If status = 403 Then Throw New System.Security.SecurityException()
                    If status <> 200 AndAlso Not (status = 400 AndAlso path = "oauth2/token") Then Throw New HttpRequestException()
                    Dim json = JObject.Parse(Await response.Content.ReadAsStringAsync().ConfigureAwait(False))
                    cancellation.ThrowIfCancellationRequested()
                    If access Is Nothing Then
                        If status = 400 AndAlso Field(json, "error") = "" Then Throw New FormatException()
                        Return json
                    End If
                    Select Case Number(json, "code")
                        Case 401
                            Throw New UnauthorizedAccessException()
                        Case 403
                            Throw New System.Security.SecurityException()
                        Case 200
                            If TypeOf json("data") Is JObject Then Return DirectCast(json("data"), JObject)
                    End Select
                    Throw New FormatException()
                End Using
            End Using
        Catch ex As OperationCanceledException When cancellation.IsCancellationRequested
            Throw New OperationCanceledException(cancellation)
        Catch ex As OperationCanceledException When path = "oauth2/token"
            Throw New TimeoutException()
        Catch ex As UnauthorizedAccessException
            If access Is Nothing Then Throw New InvalidOperationException("LoliaFRP 应用 ID 无效或已停用。")
            Throw New UnauthorizedAccessException(Expired)
        Catch ex As System.Security.SecurityException
            If path.StartsWith("user/frpc/config?", StringComparison.Ordinal) Then
                Throw New InvalidOperationException("Lolia 拒绝启动隧道，请在官网检查账号绑定、实名要求和节点权限。")
            End If
            Throw New InvalidOperationException("LoliaFRP 拒绝访问，请核对授权和节点的实名要求。")
        Catch ex As Exception
            cancellation.ThrowIfCancellationRequested()
            ' Never forward service messages, request URLs, tokens or JSON parser details.
            Throw New InvalidOperationException("请求 LoliaFRP 失败，请检查网络后重试。")
        End Try
    End Function

    Private Async Function ReadAsync(path As String, body As HttpContent, cancellation As CancellationToken) As Task(Of JObject)
        cancellation.ThrowIfCancellationRequested()
        If DateTime.UtcNow >= _expires Then Throw New UnauthorizedAccessException(Expired)
        Return Await RequestAsync(_http, path, _access, body, cancellation).ConfigureAwait(False)
    End Function

    ' Only /user/tunnel lists tunnels belonging to the authenticated user. Do not request
    ' tunnel details (which also contain a node token) or configs for unrelated services.
    Public Async Function ListAsync(port As Integer, cancellation As CancellationToken) As Task(Of List(Of Tunnel))
        If port < 1 OrElse port > 65535 Then Throw New InvalidOperationException("服务器端口无效。")
        Dim rows = Await PagesAsync(False, cancellation).ConfigureAwait(False)
        Dim matches As New List(Of JObject)
        For Each row In rows
            If Field(row, "type") <> "tcp" OrElse Number(row, "local_port") <> port Then Continue For
            Dim host = Field(row, "local_ip")
            If host <> "127.0.0.1" AndAlso Not host.Equals("localhost", StringComparison.OrdinalIgnoreCase) Then Continue For
            ' An active tunnel is already running in another client.
            If Field(row, "status") <> "inactive" OrElse Flag(row, "disabled") OrElse Not Flag(row, "enabled", True) Then Continue For
            Dim remote = Number(row, "remote_port")
            If remote < 1 OrElse remote > 65535 OrElse Not Regex.IsMatch(Field(row, "name"), "\A[a-zA-Z0-9_.-]{1,128}\z") Then Continue For
            Dim options = TryCast(row("config"), JObject)
            If options IsNot Nothing AndAlso Field(options, "proxy_protocol_version") <> "" Then Continue For
            matches.Add(row)
        Next
        Dim results As New List(Of Tunnel)
        If matches.Count = 0 Then Return results
        Dim nodes As New HashSet(Of Integer)
        For Each node In Await PagesAsync(True, cancellation).ConfigureAwait(False)
            If Field(node, "status") <> "online" OrElse (Flag(node, "need_kyc") AndAlso Not _verified) Then Continue For
            Dim protocols = TryCast(node("supported_protocols"), JArray)
            If protocols IsNot Nothing AndAlso Not protocols.Any(Function(p) p.Type = JTokenType.String AndAlso CStr(p) = "tcp") Then Continue For
            Dim id = Number(node, "id")
            If id > 0 Then nodes.Add(id)
        Next
        For Each row In matches
            Dim nodeId = Number(row, "node_id")
            If Not nodes.Contains(nodeId) Then Continue For
            Dim tunnelId = Math.Max(0, Number(row, "id"))
            Dim nodeName = DisplayText(Field(row, "node_name"))
            Dim name = Field(row, "name")
            Dim remote = Number(row, "remote_port")
            Dim label = DisplayText(Field(row, "remark"))
            If label = "" Then label = nodeName
            If label = "" Then label = "#" & Number(row, "id").ToString(CultureInfo.InvariantCulture)
            Dim address = AddressFor(Field(row, "node_address"), remote)
            label &= " · " & If(address = "", remote.ToString(CultureInfo.InvariantCulture), address)
            results.Add(New Tunnel(_owner, name, label, remote, address, tunnelId, nodeId, nodeName))
        Next
        Return results
    End Function

    ' /user/nodes is a read-only POST. Maximum page sizes are 1000 nodes or 100 tunnels.
    Private Async Function PagesAsync(nodes As Boolean, cancellation As CancellationToken) As Task(Of List(Of JObject))
        Dim rows As New List(Of JObject)
        For page = 1 To 100
            Dim index = page.ToString(CultureInfo.InvariantCulture)
            Dim data As JObject
            If nodes Then
                Dim body As New StringContent("{""page"":" & index & ",""limit"":1000}", Encoding.UTF8, "application/json")
                data = Await ReadAsync("user/nodes", body, cancellation).ConfigureAwait(False)
            Else
                data = Await ReadAsync("user/tunnel?page=" & index & "&limit=100", Nothing, cancellation).ConfigureAwait(False)
            End If
            Dim items = TryCast(data(If(nodes, "nodes", "list")), JArray)
            Dim total = Number(data, "total")
            If items Is Nothing OrElse total < 0 OrElse Number(data, "page") <> page Then Throw New InvalidOperationException(InvalidReply)
            rows.AddRange(items.OfType(Of JObject)())
            If rows.Count >= total OrElse items.Count = 0 Then Return rows
        Next
        Throw New InvalidOperationException(InvalidReply)
    End Function

    ' https://api-docs.lolia.link/399504306e0 — upstream frpc reads data.config only.
    Public Async Function ConfigAsync(tunnel As Tunnel, cancellation As CancellationToken) As Task(Of String)
        If tunnel Is Nothing OrElse tunnel.Owner IsNot _owner Then Throw New InvalidOperationException("请重新选择当前账号的隧道。")
        Dim data = Await ReadAsync("user/frpc/config?tunnel=" & Uri.EscapeDataString(tunnel.Name), Nothing, cancellation).ConfigureAwait(False)
        Try
            Dim encoded = Field(data, "config")
            If encoded.Length > 87384 Then Throw New FormatException()
            Dim toml = New UTF8Encoding(False, True).GetString(Convert.FromBase64String(encoded))
            If String.IsNullOrWhiteSpace(toml) OrElse toml.Length > 65536 OrElse toml.Contains(ChrW(0)) Then Throw New FormatException()
            Return toml
        Catch ex As Exception
            Throw New InvalidOperationException("LoliaFRP 隧道配置无效，请重新选择隧道。")
        End Try
    End Function

    Private Shared Function AddressFor(host As String, remote As Integer) As String
        If String.IsNullOrWhiteSpace(host) OrElse host.Length > 253 Then Return ""
        Dim ip As IPAddress = Nothing
        If IPAddress.TryParse(host, ip) Then
            If IPAddress.IsLoopback(ip) OrElse ip.Equals(IPAddress.Any) OrElse ip.Equals(IPAddress.IPv6Any) OrElse host.Contains("%") Then Return ""
            host = If(ip.AddressFamily = Sockets.AddressFamily.InterNetworkV6, "[" & ip.ToString() & "]", ip.ToString())
        ElseIf Uri.CheckHostName(host) <> UriHostNameType.Dns OrElse Not host.Contains(".") OrElse
               Not Regex.IsMatch(host, "\A[A-Za-z0-9.-]+\z") Then
            Return ""
        End If
        Return host & ":" & remote.ToString(CultureInfo.InvariantCulture)
    End Function

    Private Shared Function DisplayText(value As String) As String
        Dim clean = Regex.Replace(value, "[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]", "").Trim()
        Return If(clean.Length > 48, clean.Substring(0, 47) & "…", clean)
    End Function

    Private Shared Function Field(row As JObject, key As String) As String
        Dim value = row(key)
        Return If(value IsNot Nothing AndAlso value.Type = JTokenType.String, CStr(value), "")
    End Function

    Private Shared Function Number(row As JObject, key As String) As Integer
        Dim value = row(key)
        Dim n As Integer
        If value Is Nothing OrElse value.Type <> JTokenType.Integer OrElse Not Integer.TryParse(value.ToString(), n) Then Return -1
        Return n
    End Function

    Private Shared Function Flag(row As JObject, key As String, Optional fallback As Boolean = False) As Boolean
        Dim value = row(key)
        Return If(value IsNot Nothing AndAlso value.Type = JTokenType.Boolean, CBool(value), fallback)
    End Function
End Class
