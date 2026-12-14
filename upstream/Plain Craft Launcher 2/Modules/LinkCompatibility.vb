Imports System.Globalization
Imports System.Security.Cryptography

' Independent adapter for the documented legacy CE EasyTier invite representation.
' No CE assembly, launcher services, accounts or UI implementation is loaded.
Public Module LinkCompatibility
    Public Function BuildConfiguration() As JObject
        Return JObject.Parse("{""EasyTierVersion"":20604,""Downloads"":[""https://github.com/EasyTier/EasyTier/releases/download/v2.6.4/easytier-windows-{arch}-v2.6.4.zip""],""ZipSha256"":""27af91e270e554709b048bd32327fefd2dfce5062ae1e8701af7550c6f525f84"",""Argument"":""--no-tun --multi-thread --bind-device false"",""DiscoverPeerId"":94,""DiscoverPeer"":""tcp://mc1.easytier.cn:55558"",""PeersBlackList"":[],""RandomPeer"":2,""Peers"":[""tcp://public.easytier.cn:11010""],""MandatoryPeers"":[""tcp://mc1.easytier.cn:55558""],""EnableForcedPeer"":true}")
    End Function
    Private Const Alphabet As String = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ"
    Public Class Room
        Public Code As String
        Public NetworkName As String
        Public NetworkSecret As String
        Public Port As Integer
    End Class
    Public Function ParseLegacyCE(input As String) As Room
        If input Is Nothing Then Return Nothing
        Dim code = input.Trim.ToUpperInvariant()
        Dim wrapped = System.Text.RegularExpressions.Regex.Match(code, "[【\[]([2-9A-HJ-NP-Z]{9,11})[】\]]")
        If wrapped.Success Then code = wrapped.Groups(1).Value
        If code.Length < 9 OrElse code.Length > 11 Then Return Nothing
        Dim number As Long = 0
        For Each ch In code
            Dim digit = Alphabet.IndexOf(ch)
            If digit < 0 OrElse number > (Long.MaxValue - digit) \ 32 Then Return Nothing
            number = number * 32 + digit
        Next
        Dim payload = number.ToString(CultureInfo.InvariantCulture)
        If payload.Length < 11 OrElse payload.Length > 15 Then Return Nothing
        Dim port As Integer
        If Not Integer.TryParse(payload.Substring(10), port) OrElse port < 1 OrElse port > 65535 Then Return Nothing
        Return New Room With {.Code = code, .NetworkName = "PCLCELobby" & payload.Substring(0, 8), .NetworkSecret = "PCLCEETLOBBY2025" & payload.Substring(8, 2), .Port = port}
    End Function
    Public Function CreateLegacyCE(port As Integer) As Room
        If port < 1 OrElse port > 65535 Then Throw New ArgumentOutOfRangeException(NameOf(port))
        Dim bytes(7) As Byte
        Using random = RandomNumberGenerator.Create()
            random.GetBytes(bytes)
        End Using
        Dim id = 10000000L + CLng(BitConverter.ToUInt32(bytes, 0)) Mod 90000000L
        Dim secret = (BitConverter.ToUInt32(bytes, 4) Mod 100).ToString("00", CultureInfo.InvariantCulture)
        Dim number = Long.Parse(id.ToString(CultureInfo.InvariantCulture) & secret & port.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)
        Dim code = ""
        Do
            code = Alphabet(CInt(number Mod 32)) & code
            number = number \ 32
        Loop While number > 0
        Return ParseLegacyCE(code)
    End Function
End Module
