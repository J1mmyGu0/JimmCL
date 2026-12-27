using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace JimmCL.Desktop.Multiplayer;

public static class Motd
{
    private const string Codes = "0123456789abcdef";
    private static readonly string[] Names =
    [
        "black", "dark_blue", "dark_green", "dark_aqua", "dark_red", "dark_purple", "gold", "gray",
        "dark_gray", "blue", "green", "aqua", "red", "light_purple", "yellow", "white"
    ];
    private static readonly string[] Palette =
    [
        "#000000", "#0000AA", "#00AA00", "#00AAAA", "#AA0000", "#AA00AA", "#FFAA00", "#AAAAAA",
        "#555555", "#5555FF", "#55FF55", "#55FFFF", "#FF5555", "#FF55FF", "#FFFF55", "#FFFFFF"
    ];

    public static Border Frame(TextBlock text) => new()
    {
        Background = new SolidColorBrush(Color.Parse("#171C25")), Padding = new Thickness(12),
        CornerRadius = new CornerRadius(6), Child = text
    };

    public static void Render(TextBlock output, string message)
    {
        output.Inlines!.Clear();
        string current = "#FFFFFF";
        bool bold = false, italic = false, underline = false, strike = false;
        var part = new StringBuilder();
        void Flush()
        {
            if (part.Length == 0) return;
            var run = new Run
            {
                Text = part.ToString(), Foreground = new SolidColorBrush(Color.Parse(current)),
                FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
                FontStyle = italic ? FontStyle.Italic : FontStyle.Normal
            };
            if (strike) run.TextDecorations = TextDecorations.Strikethrough;
            else if (underline) run.TextDecorations = TextDecorations.Underline;
            output.Inlines!.Add(run);
            part.Clear();
        }
        for (int i = 0; i < message.Length; ++i)
        {
            if (message[i] != '§' || i + 1 == message.Length) { part.Append(message[i]); continue; }
            Flush();
            var code = char.ToLowerInvariant(message[++i]);
            var index = Codes.IndexOf(code);
            if (index >= 0 || code == 'r')
            {
                current = index < 0 ? "#FFFFFF" : Palette[index];
                bold = italic = underline = strike = false;
            }
            else if (code == 'l') bold = true;
            else if (code == 'o') italic = true;
            else if (code == 'n') underline = true;
            else if (code == 'm') strike = true;
        }
        Flush();
    }

    public static async Task<string> QueryAsync(string address, CancellationToken ct = default)
    {
        if (!Uri.TryCreate("tcp://" + address.Trim(), UriKind.Absolute, out var target) ||
            target.Host.Length is 0 or > 255 || target.UserInfo != "" || target.Port == 0 ||
            target.AbsolutePath is not ("" or "/") || target.Query != "" || target.Fragment != "")
            throw new ArgumentException("Invalid Minecraft server address.");
        int port = target.Port < 0 ? 25565 : target.Port;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        using var client = new TcpClient();
        await client.ConnectAsync(target.DnsSafeHost, port, timeout.Token);
        await using var stream = client.GetStream();
        using var frame = new MemoryStream();
        using var writer = new BinaryWriter(frame, Encoding.UTF8, leaveOpen: true);
        writer.Write7BitEncodedInt(0);
        writer.Write7BitEncodedInt(767);
        writer.Write(target.DnsSafeHost);
        writer.Write((byte)(port >> 8));
        writer.Write((byte)port);
        writer.Write7BitEncodedInt(1);
        using var packet = new MemoryStream();
        using var packetWriter = new BinaryWriter(packet, Encoding.UTF8, leaveOpen: true);
        packetWriter.Write7BitEncodedInt((int)frame.Length);
        packetWriter.Write(frame.ToArray());
        packetWriter.Write((byte)1);
        packetWriter.Write((byte)0);
        await stream.WriteAsync(packet.ToArray(), timeout.Token);
        var head = new byte[3];
        int length = 0;
        for (int i = 0; i < head.Length; ++i)
        {
            await stream.ReadExactlyAsync(head.AsMemory(i, 1), timeout.Token);
            length |= (head[i] & 127) << (i * 7);
            if (head[i] < 128) break;
            if (i == head.Length - 1) throw new InvalidDataException();
        }
        if (length is < 2 or > 1_048_576) throw new InvalidDataException();
        byte[] bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes, timeout.Token);
        using var reader = new BinaryReader(new MemoryStream(bytes));
        if (reader.Read7BitEncodedInt() != 0) throw new InvalidDataException();
        int jsonLength = reader.Read7BitEncodedInt();
        if (jsonLength != length - reader.BaseStream.Position) throw new InvalidDataException();
        using var document = JsonDocument.Parse(bytes.AsMemory((int)reader.BaseStream.Position, jsonLength));
        var output = new StringBuilder();
        Append(document.RootElement.GetProperty("description"), output, "");
        return output.ToString();
    }

    private static void Append(JsonElement node, StringBuilder output, string inherited)
    {
        if (node.ValueKind == JsonValueKind.String) output.Append(node.GetString());
        else if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in node.EnumerateArray()) Append(child, output, inherited);
        }
        else if (node.ValueKind == JsonValueKind.Object)
        {
            var style = inherited;
            if (node.TryGetProperty("color", out var color) && color.ValueKind == JsonValueKind.String)
            {
                int index = Array.IndexOf(Names, color.GetString());
                if (index >= 0) style = "§" + Codes[index];
            }
            foreach (var (key, code) in new[] { ("bold", "l"), ("italic", "o"), ("underlined", "n"), ("strikethrough", "m") })
                if (node.TryGetProperty(key, out var property) && property.ValueKind == JsonValueKind.True)
                    style += "§" + code;
            if (style != inherited) output.Append(style);
            if (node.TryGetProperty("text", out var text)) output.Append(text.GetString());
            if (node.TryGetProperty("extra", out var extra)) Append(extra, output, style);
            if (style != inherited) output.Append("§r").Append(inherited);
        }
    }
}
