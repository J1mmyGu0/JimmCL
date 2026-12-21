Option Strict On

Imports System.Globalization
Imports System.IO
Imports System.Net.Http
Imports System.Security.Cryptography
Imports System.Text
Imports System.Threading
Imports System.Threading.Tasks

Partial Friend NotInheritable Class LoliaAccount
    ' Only the device grant's access token and original expiry survive a restart.
    ' Bind the DPAPI payload to this user, application and set of OAuth scopes.
    Friend NotInheritable Class LocalSession
        Private Shared ReadOnly Context As Byte() = Encoding.UTF8.GetBytes("JimmCL/Lolia/v1/" & ClientId & "/" & Scopes)
        Private Const Unavailable As String = "无法读取本机保存的 Lolia 登录信息，请重试或退出登录。"
        Private ReadOnly FileName As String

        Public Sub New()
            Me.New(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JimmCL", "Lolia"))
        End Sub

        Friend Sub New(folder As String)
            FileName = Path.Combine(folder, "session.dat")
        End Sub

        Public Function Exists() As Boolean
            Return File.Exists(FileName)
        End Function

        Public Function Forget() As Boolean
            Try
                File.Delete(FileName)
                Return True
            Catch ex As DirectoryNotFoundException
                Return True
            Catch
                Return False
            End Try
        End Function

        Public Function TrySave(account As LoliaAccount) As Boolean
            Dim temp = FileName & "." & Guid.NewGuid().ToString("N") & ".tmp"
            Dim plain As Byte() = Nothing
            Try
                If account._expires <= DateTime.UtcNow Then Return False
                plain = Encoding.UTF8.GetBytes(account._expires.Ticks.ToString(CultureInfo.InvariantCulture) & vbLf & account._access)
                Dim encrypted = ProtectedData.Protect(plain, Context, DataProtectionScope.CurrentUser)
                Directory.CreateDirectory(Path.GetDirectoryName(FileName))
                Using output As New FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                    output.Write(encrypted, 0, encrypted.Length)
                End Using
                If Exists() Then
                    File.Replace(temp, FileName, Nothing)
                Else
                    File.Move(temp, FileName)
                End If
                Return True
            Catch
                ' Never fall back to plaintext or report the underlying exception.
                Return False
            Finally
                If plain IsNot Nothing Then Array.Clear(plain, 0, plain.Length)
                Try
                    File.Delete(temp)
                Catch
                End Try
            End Try
        End Function

        Public Async Function RestoreAsync(cancellation As CancellationToken, Optional http As HttpClient = Nothing) As Task(Of LoliaAccount)
            cancellation.ThrowIfCancellationRequested()
            Dim encrypted As Byte()
            Try
                Using input As New FileStream(FileName, FileMode.Open, FileAccess.Read, FileShare.Read)
                    If input.Length < 1 OrElse input.Length > 32768 Then Throw New InvalidDataException()
                    Using reader As New BinaryReader(input)
                        encrypted = reader.ReadBytes(CInt(input.Length))
                    End Using
                End Using
            Catch ex As Exception When TypeOf ex Is FileNotFoundException OrElse TypeOf ex Is DirectoryNotFoundException
                Return Nothing
            Catch ex As InvalidDataException
                Throw New UnauthorizedAccessException(Expired)
            Catch
                Throw New InvalidOperationException(Unavailable)
            End Try
            Dim access As String
            Dim expiresUtc As DateTime
            Dim plain As Byte() = Nothing
            Try
                plain = ProtectedData.Unprotect(encrypted, Context, DataProtectionScope.CurrentUser)
                Dim fields = New UTF8Encoding(False, True).GetString(plain).Split(ChrW(10))
                If fields.Length <> 2 Then Throw New FormatException()
                expiresUtc = New DateTime(Long.Parse(fields(0), CultureInfo.InvariantCulture), DateTimeKind.Utc)
                access = fields(1)
                If expiresUtc <= DateTime.UtcNow OrElse Not ValidAccessToken(access) Then Throw New FormatException()
            Catch
                Throw New UnauthorizedAccessException(Expired)
            Finally
                If plain IsNot Nothing Then Array.Clear(plain, 0, plain.Length)
            End Try
            ' Recheck the identity and node permissions before showing the account.
            ' A transport failure does not mean that the user revoked the grant.
            Dim transport = If(http, Client)
            Dim user = Await RequestAsync(transport, "user/info", access, Nothing, cancellation).ConfigureAwait(False)
            cancellation.ThrowIfCancellationRequested()
            If expiresUtc <= DateTime.UtcNow Then Throw New UnauthorizedAccessException(Expired)
            Return New LoliaAccount(transport, access, expiresUtc, user)
        End Function
    End Class
End Class
