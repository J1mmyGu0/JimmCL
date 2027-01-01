using System.Buffers.Binary;
using JimmCL.Desktop.Skins;

namespace JimmCL.Desktop.Social;

// Compose a face from a validated skin. The pixels stay on the computer;
// a public Java name and short skin revision go to opted-in friends.
internal static class ProfileFace
{
    const int ByteCount = 8 * 8 * 3;

    internal static bool ValidName(string? value) => value is { Length: >= 3 and <= 16 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    internal static string LocalName(DesktopContext ctx) =>
        ctx.Accounts.HasProfile && ctx.Account is { Type:"msa" } account &&
        account.Name == ctx.Settings.ProfileName && ValidName(account.Name) ? account.Name : "";

    internal static bool ValidRevision(string value) => value.Length == 0 ||
        value.Length == 16 && value.All(char.IsAsciiHexDigit);

    internal static string Reference(DesktopContext ctx)
    {
        string name = LocalName(ctx);
        if (name.Length == 0) return "";
        string key = TextureKey(ctx.Settings.ProfileSkin);
        return name + ":" + (key.Length >= 16 ? key[^16..].ToLowerInvariant() : "");
    }

    static string TextureKey(string address)
    {
        const string prefix = "/texture/";
        if (!Uri.TryCreate(address,UriKind.Absolute,out var url) ||
            url.Scheme != "https" || url.Host != "textures.minecraft.net" || !url.IsDefaultPort ||
            url.UserInfo != "" || url.Query != "" || url.Fragment != "" ||
            !url.AbsolutePath.StartsWith(prefix,StringComparison.Ordinal)) return "";
        string key = url.AbsolutePath[prefix.Length..];
        return key.Length is >= 16 and <= 64 && key.All(char.IsAsciiHexDigit) ? key : "";
    }

    internal static string Read(DesktopContext ctx)
    {
        if (LocalName(ctx).Length == 0) return "";
        if (ctx.CurrentAppliedSkin is { } applied) return FromPng(applied);
        string key = TextureKey(ctx.Settings.ProfileSkin);
        if (key.Length == 0) return "";
        try
        {
            string folder = Path.Combine(ctx.Data,"avatars");
            string file = Path.Combine(folder,key + ".png");
            if (!File.Exists(file) || (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0 ||
                (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) return "";
            using var stream = File.OpenRead(file);
            if (stream.Length is < 33 or > SkinImage.MaxFileBytes) return "";
            var data = new byte[(int)stream.Length];
            stream.ReadExactly(data);
            return FromPng(data);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or OverflowException)
        {
            return "";
        }
    }

    internal static string FromPng(byte[] data)
    {
        // Restrict dimensions before the general PNG decoder allocates pixels.
        if (data.Length is < 33 or > SkinImage.MaxFileBytes ||
            !data.AsSpan(12,4).SequenceEqual("IHDR"u8) ||
            BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(16)) != 64 ||
            BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(20)) is not (32 or 64)) return "";
        var skin = SkinImage.Decode(data);
        return SkinImage.IsJavaSkin(skin) ? Extract(skin) : "";
    }

    static string Extract(SkinTexture skin)
    {
        // Same legacy opaque-overlay detection as LaunchPanel.Avatar.
        int Offset(int x,int y) => (skin.Width * y + x) * 4;
        uint Pixel(int x,int y) => BinaryPrimitives.ReadUInt32LittleEndian(skin.Pixels.AsSpan(Offset(x,y)));
        uint p1 = Pixel(1,1), p2 = Pixel(63,skin.Height-1), p3 = Pixel(62,skin.Height/2-2), hat = Pixel(41,9);
        bool showHat = (p1 >> 24) == 0 || (p2 >> 24) == 0 || (p3 >> 24) == 0 ||
            (p1 != hat && p2 != hat && p3 != hat);
        Span<byte> rgb = stackalloc byte[ByteCount];
        for (int i = 0; i < 64; i++)
        {
            int face = Offset(8 + i%8,8 + i/8);
            int overlay = face + 32*4;
            int alpha = showHat ? skin.Pixels[overlay+3] : 0;
            for (int c = 0; c < 3; c++)
            {
                int background = skin.Pixels[face+2-c] * skin.Pixels[face+3] / 255;
                int foreground = skin.Pixels[overlay+2-c];
                rgb[3*i+c] = (byte)((background*(255-alpha) + foreground*alpha + 127)/255);
            }
        }
        return Convert.ToBase64String(rgb);
    }

    // Exactly 192 bytes have no padding. Reject whitespace, padding and all
    // characters outside the base64 alphabet before accepting a peer's frame.
    internal static bool Valid(string? value) => value is { Length: 256 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '/');

    internal static SkinTexture Decode(string value)
    {
        if (!Valid(value)) throw new InvalidDataException("Invalid portrait.");
        byte[] rgb = Convert.FromBase64String(value);
        var bgra = new byte[64*4];
        for (int i = 0; i < 64; i++)
        {
            bgra[4*i] = rgb[3*i+2];
            bgra[4*i+1] = rgb[3*i+1];
            bgra[4*i+2] = rgb[3*i];
            bgra[4*i+3] = 255;
        }
        return new(8,8,bgra);
    }
}
