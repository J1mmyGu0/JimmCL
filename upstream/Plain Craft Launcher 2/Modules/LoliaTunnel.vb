Imports System.IO
Imports System.Net
Imports System.Text.RegularExpressions
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq

' Only handle the flat TOML subset emitted by /user/frpc/config. Never hand the
' returned configuration to frpc directly. Unknown settings do not cross into the worker.
Friend NotInheritable Class LoliaTunnel
    Private Sub New()
    End Sub

    Private Shared Function ReadValues(toml As String) As Dictionary(Of String, String)
        If String.IsNullOrWhiteSpace(toml) OrElse toml.Length > 65536 OrElse toml.Contains("{{") Then Throw New InvalidDataException()
        Dim values As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        Dim prefix As String = ""
        Dim foundProxy = False
        For Each raw In toml.TrimStart(ChrW(&HFEFF)).Split(ChrW(10))
            Dim line = raw.Trim()
            If line = "" OrElse line.StartsWith("#") Then Continue For
            If line.StartsWith("[") Then
                Dim header = line.Split("#"c)(0).Trim()
                If header = "[[proxies]]" Then
                    If foundProxy Then Throw New InvalidDataException()
                    foundProxy = True
                    prefix = "proxies."
                Else
                    If Not Regex.IsMatch(header, "^\[[A-Za-z0-9_.-]+\]$") Then Throw New InvalidDataException()
                    prefix = header.Substring(1, header.Length - 2) & "."
                End If
                Continue For
            End If
            Dim separator = line.IndexOf("="c)
            If separator < 1 Then Throw New InvalidDataException()
            Dim key = prefix & line.Substring(0, separator).Trim()
            Select Case key.ToLowerInvariant()
                Case "serveraddr", "serverport", "user", "auth.method", "auth.token", "metadatas.token",
                     "transport.tls.enable", "transport.protocol", "proxies.name", "proxies.type",
                     "proxies.localip", "proxies.localport", "proxies.remoteport", "proxies.transport.usecompression",
                     "proxies.transport.useencryption", "proxies.transport.proxyprotocolversion",
                     "proxies.transport.bandwidthlimit", "proxies.transport.bandwidthlimitmode"
                    Dim scalar = Regex.Match(line.Substring(separator + 1), "^\s*(?:""([^""\\]*)""|'([^']*)'|([0-9]+|true|false))\s*(?:#.*)?$")
                    If Not scalar.Success OrElse values.ContainsKey(key) Then Throw New InvalidDataException()
                    Dim value = scalar.Groups(1).Value & scalar.Groups(2).Value & scalar.Groups(3).Value
                    If value.Length > 4096 OrElse value.Any(Function(c) Char.IsControl(c)) Then Throw New InvalidDataException()
                    values.Add(key, value)
            End Select
        Next
        If Not foundProxy Then Throw New InvalidDataException()
        Return values
    End Function

    Private Shared Function Opt(values As Dictionary(Of String, String), key As String, Optional fallback As String = "") As String
        Dim value As String = Nothing
        Return If(values.TryGetValue(key, value), value, fallback)
    End Function

    Public Shared Function BuildConfig(toml As String, localPort As Integer, remotePort As Integer) As String
        Const invalid As String = "无法读取 Lolia 隧道配置，请刷新隧道列表后重试。"
        Dim data As Dictionary(Of String, String)
        Try
            data = ReadValues(toml)
        Catch
            Throw New InvalidDataException(invalid)
        End Try

        ' Lolia authenticates some nodes with user + metadatas.token only.
        ' auth.token is an independent FRP credential. Never substitute one for the other.
        Dim authToken = Opt(data, "auth.token")
        Dim metadataToken = Opt(data, "metadatas.token")
        If Opt(data, "auth.method", "token") <> "token" OrElse
           (String.IsNullOrWhiteSpace(authToken) AndAlso String.IsNullOrWhiteSpace(metadataToken)) Then
            Throw New InvalidDataException("Lolia 隧道缺少可用的认证信息，请重新登录后刷新隧道。")
        End If
        Dim host = Opt(data, "serverAddr")
        Dim port As Integer
        Dim transport = Opt(data, "transport.protocol", "tcp")
        Dim proxyName = Opt(data, "proxies.name")
        If Not Integer.TryParse(Opt(data, "serverPort"), port) OrElse port < 1 OrElse port > 65535 OrElse
           Uri.CheckHostName(host) = UriHostNameType.Unknown OrElse Not {"tcp", "kcp"}.Contains(transport) OrElse
           Not Regex.IsMatch(proxyName, "^[a-zA-Z0-9_.-]{1,128}$") OrElse Opt(data, "proxies.type") <> "tcp" Then
            Throw New InvalidDataException(invalid)
        End If
        If Not String.Equals(Opt(data, "transport.tls.enable", "true"), "true", StringComparison.OrdinalIgnoreCase) Then
            Throw New InvalidDataException("Lolia 节点连接需要启用 TLS，请检查隧道配置。")
        End If
        If Opt(data, "proxies.transport.proxyProtocolVersion") <> "" Then
            Throw New InvalidDataException("请在「管理隧道」中关闭该隧道的代理协议，然后刷新。")
        End If
        Dim local, remote As Integer
        If localPort < 1 OrElse localPort > 65535 OrElse remotePort < 1 OrElse remotePort > 65535 OrElse
           Not {"127.0.0.1", "localhost"}.Contains(Opt(data, "proxies.localIP").ToLowerInvariant()) OrElse
           Not Integer.TryParse(Opt(data, "proxies.localPort"), local) OrElse local <> localPort OrElse
           Not Integer.TryParse(Opt(data, "proxies.remotePort"), remote) OrElse remote <> remotePort Then
            Throw New InvalidDataException("隧道地址或端口与当前服务器不匹配，请在「管理隧道」中核对后刷新。")
        End If
        Dim limit = Opt(data, "proxies.transport.bandwidthLimit")
        Dim mode = Opt(data, "proxies.transport.bandwidthLimitMode")
        If (limit <> "" AndAlso Not Regex.IsMatch(limit, "^\d{1,9}(?:\.\d+)?(?:KB|MB)$")) OrElse
           (mode <> "" AndAlso mode <> "server" AndAlso mode <> "client") Then Throw New InvalidDataException(invalid)
        Try
            Dim result = JObject.FromObject(New With {
                .serverAddr = host, .serverPort = port, .user = Opt(data, "user"),
                .transport = New With {.protocol = transport, .tls = New With {.enable = True}},
                .log = New With {.[to] = "console", .level = "info", .disablePrintColor = True},
                .proxies = {New With {
                    .name = proxyName, .type = "tcp", .localIP = "127.0.0.1", .localPort = localPort, .remotePort = remotePort,
                    .transport = New With {
                        .useEncryption = Boolean.Parse(Opt(data, "proxies.transport.useEncryption", "false")),
                        .useCompression = Boolean.Parse(Opt(data, "proxies.transport.useCompression", "false"))
                    }
                }}
            })
            If Not String.IsNullOrWhiteSpace(authToken) Then result("auth") = JObject.FromObject(New With {.method = "token", .token = authToken})
            If Not String.IsNullOrWhiteSpace(metadataToken) Then result("metadatas") = New JObject(New JProperty("token", metadataToken))
            Dim proxyTransport = result("proxies")(0)("transport")
            If limit <> "" Then proxyTransport("bandwidthLimit") = limit
            If mode <> "" Then proxyTransport("bandwidthLimitMode") = mode
            Return result.ToString(Formatting.None)
        Catch
            ' Parsing errors can contain raw values, including credentials.
            Throw New InvalidDataException(invalid)
        End Try
    End Function
End Class
