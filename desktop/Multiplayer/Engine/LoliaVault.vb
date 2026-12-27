Option Strict On
Imports System.Globalization

Partial Friend NotInheritable Class LoliaAccount
    ' DesktopContext.Vault decides whether this platform supports protected storage.
    Friend Const VaultKey As String = "lolia-v1-" & ClientId

    Friend Function ForVault() As String
        Return _expires.Ticks.ToString(CultureInfo.InvariantCulture) & vbLf & _access
    End Function

    Friend Shared Async Function RestoreAsync(value As String, ct As CancellationToken) As Task(Of LoliaAccount)
        If String.IsNullOrWhiteSpace(value) Then Return Nothing
        Dim fields = value.Split(ChrW(10))
        Dim ticks As Long
        If fields.Length <> 2 OrElse Not Long.TryParse(fields(0), NumberStyles.None, CultureInfo.InvariantCulture, ticks) OrElse
           ticks > DateTime.MaxValue.Ticks OrElse ticks <= DateTime.UtcNow.Ticks OrElse Not ValidAccessToken(fields(1)) Then
            Throw New UnauthorizedAccessException(Expired)
        End If
        Dim user = Await RequestAsync(Client, "user/info", fields(1), Nothing, ct).ConfigureAwait(False)
        ct.ThrowIfCancellationRequested()
        Return New LoliaAccount(Client, fields(1), New DateTime(ticks, DateTimeKind.Utc), user)
    End Function
End Class
