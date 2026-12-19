Imports System.Net
Imports System.Net.Http
Imports System.Security.Cryptography
Imports System.Threading.Tasks
Imports Newtonsoft.Json.Linq

''' <summary>构筑者只读资源源。密钥仅发送给目录 API。</summary>
Friend NotInheritable Class BuilderModSource
    Friend Const Website As String = "http://www.ddmine.qd.je/"
    Private Shared ReadOnly Origin As New Uri(Website)
    Private Shared ReadOnly Api As New Uri(Origin, "api/launcher/")
    Private Const KeyName As String = "JIMMCL_BUILDER_MOD_API_KEY"
    Private Shared ReadOnly Client As New HttpClient(New HttpClientHandler With {
        .AllowAutoRedirect = False, .UseCookies = False
    }) With {.Timeout = TimeSpan.FromSeconds(20), .MaxResponseContentBufferSize = 4 * 1024 * 1024}

    Private Shared ReadOnly EmbeddedKey As New Lazy(Of String)(AddressOf ReadEmbeddedKey)

    Private Shared Function ReadEmbeddedKey() As String
        Using stream = GetType(BuilderModSource).Assembly.GetManifestResourceStream("JimmCL.BuilderCatalogKey")
            If stream Is Nothing Then Return Nothing
            Using reader As New IO.StreamReader(stream, System.Text.Encoding.UTF8)
                Return reader.ReadToEnd().Trim()
            End Using
        End Using
    End Function

    Friend Shared Function HasConfiguredKey() As Boolean
        Return Not String.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(KeyName)) OrElse
            Not String.IsNullOrWhiteSpace(EmbeddedKey.Value) OrElse IO.File.Exists(KeyPath)
    End Function

    Private Shared ReadOnly KeyPath As String = IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JimmCL", "BuilderModApiKey.dat")

    Private Shared Function ReadKey() As String
        Dim overrideKey = Environment.GetEnvironmentVariable(KeyName)
        If Not String.IsNullOrWhiteSpace(overrideKey) Then Return overrideKey
        If Not String.IsNullOrWhiteSpace(EmbeddedKey.Value) Then Return EmbeddedKey.Value
        If Not IO.File.Exists(KeyPath) Then Return Nothing
        Dim data = ProtectedData.Unprotect(IO.File.ReadAllBytes(KeyPath), Nothing, DataProtectionScope.CurrentUser)
        Return System.Text.Encoding.UTF8.GetString(data)
    End Function
    Private Shared Async Function ReadJsonAsync(path As String) As Task(Of JToken)
        Dim key = ReadKey()
        If String.IsNullOrWhiteSpace(key) Then Throw New InvalidOperationException("此构建缺少构筑者源配置，请下载 JimmCL 官方发行版。")
        Using request As New HttpRequestMessage(HttpMethod.Get, New Uri(Api, path))
            request.Headers.Add("X-API-Key", key.Trim())
            Using response = Await Client.SendAsync(request).ConfigureAwait(False)
                If response.StatusCode = HttpStatusCode.Unauthorized Then Throw New InvalidOperationException("构筑者站点拒绝了 API 密钥。")
                response.EnsureSuccessStatusCode()
                Return JToken.Parse(Await response.Content.ReadAsStringAsync().ConfigureAwait(False))
            End Using
        End Using
    End Function

    Friend Shared Async Function SearchAsync(query As String, offset As Integer, limit As Integer, version As String, loaders As ModLoaders, category As String) As Task(Of JObject)
        Dim facets As New JArray
        facets.Add(New JArray("project_type:mod"))
        If Not String.IsNullOrWhiteSpace(version) Then facets.Add(New JArray("versions:" & version))
        If loaders <> ModLoaders.None Then
            Dim loaderFilters As New JArray
            For Each loaderName In Resource.GetModLoaderCategoryNames(loaders)
                loaderFilters.Add("categories:" & loaderName)
            Next
            If loaderFilters.Count > 0 Then facets.Add(loaderFilters)
        End If
        If Not String.IsNullOrWhiteSpace(category) Then facets.Add(New JArray("categories:" & category))
        Return CType(Await ReadJsonAsync($"v2/search?limit={limit}&offset={offset}" &
                                             "&query=" & Uri.EscapeDataString(query) &
                                             "&facets=" & Uri.EscapeDataString(facets.ToString(Newtonsoft.Json.Formatting.None))).ConfigureAwait(False), JObject)
    End Function

    Private Shared Function CatalogId(id As String) As String
        If id.StartsWith("builder:", StringComparison.Ordinal) Then id = id.Substring("builder:".Length)
        If Not System.Text.RegularExpressions.Regex.IsMatch(id, "\A[A-Za-z0-9_-]{1,100}\z") Then
            Throw New InvalidDataException("无效的项目编号。")
        End If
        Return id
    End Function

    Friend Shared Function GetProject(id As String) As JObject
        Return CType(ReadJsonAsync("v2/project/" & CatalogId(id)).GetAwaiter().GetResult(), JObject)
    End Function

    Friend Shared Async Function VersionsAsync(id As String) As Task(Of JArray)
        Return CType(Await ReadJsonAsync("v2/project/" & CatalogId(id) & "/version").ConfigureAwait(False), JArray)
    End Function

    Friend Shared Function DownloadUri(file As JObject) As Uri
        Dim address As Uri = Nothing
        If Not Uri.TryCreate(CStr(file("url")), UriKind.Absolute, address) OrElse
           (address.Scheme <> Uri.UriSchemeHttp AndAlso address.Scheme <> Uri.UriSchemeHttps) OrElse
           Not String.Equals(address.Host, Origin.Host, StringComparison.OrdinalIgnoreCase) OrElse
           Not address.IsDefaultPort OrElse address.UserInfo <> "" OrElse
           Not address.AbsolutePath.StartsWith("/links/dl/", StringComparison.Ordinal) OrElse
           Not address.AbsolutePath.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) Then
            Throw New InvalidDataException("下载地址无效。")
        End If
        Return address
    End Function

End Class
