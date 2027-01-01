using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace JimmCL.Desktop.Skins;

internal enum SkinModel
{
    Classic,
    Slim
}

internal sealed record SkinTexture(int Width, int Height, byte[] Pixels)
{
    public bool IsLegacy => Height * 2 == Width;
    public bool IsHd => Width != 64;
    public bool IsJavaSkin => Width == 64 && (Height == 64 || Height == 32);
}

// Minimal PNG decoder plus the front/back wardrobe projection used by the
// original PCL Wardrobe module. Keeping pixel decoding in BCL code makes the
// store and validation independent of the current UI theme.
internal static class SkinImage
{
    public const int MaxFileBytes = 2 * 1024 * 1024;
    private const int MaxDimension = 4096;
    private const long MaxPixels = 4096L * 4096L;
    private const long MaxInflatedBytes = 128L * 1024L * 1024L;
    private const int PreviewWidth = 336;
    private const int PreviewHeight = 280;
    private const double PreviewZoom = 7.0;
    private static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];
    private static readonly uint[] CrcTable = CreateCrcTable();

    public static bool IsWardrobeLayout(SkinTexture texture) =>
        texture.Width > 0 && texture.Height > 0 && texture.Width % 64 == 0 &&
        (texture.Height == texture.Width || texture.Height * 2 == texture.Width);

    public static bool IsJavaSkin(SkinTexture texture) => texture.IsJavaSkin;

    public static SkinTexture Decode(byte[] data)
    {
        if (data is null || data.Length < 33 || data.Length > MaxFileBytes)
            throw new InvalidDataException("Invalid PNG size.");
        if (!data.AsSpan(0, 8).SequenceEqual(PngSignature))
            throw new InvalidDataException("Not a PNG image.");

        int width = 0;
        int height = 0;
        int bitDepth = 0;
        int colorType = 0;
        int interlace = 0;
        byte[]? palette = null;
        byte[]? transparency = null;
        bool hasHeader = false;
        bool hasEnd = false;
        using var compressed = new MemoryStream();

        int position = 8;
        while (position + 12 <= data.Length)
        {
            uint lengthValue = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(position, 4));
            if (lengthValue > int.MaxValue || position + 12L + lengthValue > data.Length)
                throw new InvalidDataException("Invalid PNG chunk length.");
            int length = (int)lengthValue;
            string type = Encoding.ASCII.GetString(data, position + 4, 4);
            int chunkStart = position + 4;
            int dataStart = position + 8;
            uint storedCrc = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(dataStart + length, 4));
            uint actualCrc = Crc32(data.AsSpan(chunkStart, 4 + length));
            if (storedCrc != actualCrc)
                throw new InvalidDataException("Corrupt PNG chunk.");

            ReadOnlySpan<byte> payload = data.AsSpan(dataStart, length);
            switch (type)
            {
                case "IHDR":
                    if (length != 13 || hasHeader)
                        throw new InvalidDataException("Invalid PNG header.");
                    width = (int)BinaryPrimitives.ReadUInt32BigEndian(payload[..4]);
                    height = (int)BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(4, 4));
                    bitDepth = payload[8];
                    colorType = payload[9];
                    int compression = payload[10];
                    int filter = payload[11];
                    interlace = payload[12];
                    if (width < 1 || height < 1 || width > MaxDimension || height > MaxDimension ||
                        (long)width * height > MaxPixels)
                        throw new InvalidDataException("PNG dimensions are too large.");
                    if (compression != 0 || filter != 0 || interlace > 1)
                        throw new InvalidDataException("Unsupported PNG encoding.");
                    ValidateColorType(colorType, bitDepth);
                    hasHeader = true;
                    break;
                case "PLTE":
                    if (length == 0 || length % 3 != 0 || length > 768)
                        throw new InvalidDataException("Invalid PNG palette.");
                    palette = payload.ToArray();
                    break;
                case "tRNS":
                    transparency = payload.ToArray();
                    break;
                case "IDAT":
                    if (!hasHeader)
                        throw new InvalidDataException("PNG data appears before its header.");
                    compressed.Write(payload);
                    break;
                case "IEND":
                    hasEnd = true;
                    position = dataStart + length + 4;
                    goto Finished;
                default:
                    break;
            }
            position = dataStart + length + 4;
        }

    Finished:
        if (!hasHeader || !hasEnd || compressed.Length == 0)
            throw new InvalidDataException("Incomplete PNG image.");
        if (colorType == 3 && palette is null)
            throw new InvalidDataException("PNG palette is missing.");

        int channels = colorType switch
        {
            0 => 1,
            2 => 3,
            3 => 1,
            4 => 2,
            6 => 4,
            _ => throw new InvalidDataException("Unsupported PNG color type.")
        };
        int bitsPerPixel = channels * bitDepth;
        int bytesPerPixel = Math.Max(1, (bitsPerPixel + 7) / 8);
        long expected = interlace == 0
            ? (long)height * (1 + ((long)width * bitsPerPixel + 7) / 8)
            : InterlacedLength(width, height, bitsPerPixel);
        if (expected <= 0 || expected > MaxInflatedBytes || expected > int.MaxValue)
            throw new InvalidDataException("PNG pixel data is too large.");

        byte[] raw = new byte[(int)expected];
        int rawRead = 0;
        using (var input = new MemoryStream(compressed.ToArray(), writable: false))
        using (var zlib = new ZLibStream(input, CompressionMode.Decompress))
        {
            while (rawRead < raw.Length)
            {
                int read = zlib.Read(raw, rawRead, raw.Length - rawRead);
                if (read <= 0)
                    break;
                rawRead += read;
            }
        }
        if (rawRead != raw.Length)
            throw new InvalidDataException("PNG image data is incomplete.");

        byte[] pixels = new byte[checked(width * height * 4)];
        int offset = 0;
        if (interlace == 0)
        {
            DecodePass(raw, ref offset, width, height, 0, 0, 1, 1, bitsPerPixel, bytesPerPixel,
                colorType, bitDepth, palette, transparency, pixels, width);
        }
        else
        {
            ReadOnlySpan<int> startX = [0, 4, 0, 2, 0, 1, 0];
            ReadOnlySpan<int> startY = [0, 0, 4, 0, 2, 0, 1];
            ReadOnlySpan<int> stepX = [8, 8, 4, 4, 2, 2, 1];
            ReadOnlySpan<int> stepY = [8, 8, 8, 4, 4, 2, 2];
            for (int pass = 0; pass < 7; pass++)
            {
                int passWidth = width > startX[pass]
                    ? (width - startX[pass] + stepX[pass] - 1) / stepX[pass]
                    : 0;
                int passHeight = height > startY[pass]
                    ? (height - startY[pass] + stepY[pass] - 1) / stepY[pass]
                    : 0;
                if (passWidth <= 0 || passHeight <= 0)
                    continue;
                DecodePass(raw, ref offset, passWidth, passHeight, startX[pass], startY[pass],
                    stepX[pass], stepY[pass], bitsPerPixel, bytesPerPixel, colorType, bitDepth,
                    palette, transparency, pixels, width);
            }
        }
        return new SkinTexture(width, height, pixels);
    }

    public static byte[] RenderPixels(SkinTexture texture, bool slim)
    {
        bool legacy = texture.IsLegacy;
        int arm = slim && !legacy ? 3 : 4;
        var canvas = new SkinCanvas(texture);
        for (int view = 0; view <= 1; view++)
        {
            bool back = view == 1;
            canvas.OffsetX = 4 + view * 24;
            canvas.Part(4 - arm, 8, 2, arm, 12, 4,
                back && !legacy ? 32 : 40, back && !legacy ? 48 : 16,
                back ? 48 : 40, back ? 48 : 32, back, !legacy);
            canvas.Part(4, 20, 2, 4, 12, 4,
                back && !legacy ? 16 : 0, back && !legacy ? 48 : 16,
                0, back ? 48 : 32, back, !legacy);
            canvas.Part(8, 20, 2, 4, 12, 4,
                back || legacy ? 0 : 16, back || legacy ? 16 : 48,
                0, back ? 32 : 48, back, !legacy);
            canvas.Part(4, 8, 2, 8, 12, 4, 16, 16, 16, 32, back, !legacy);
            canvas.Part(12, 8, 2, arm, 12, 4,
                back || legacy ? 40 : 32, back || legacy ? 16 : 48,
                back ? 40 : 48, back ? 32 : 48, back, !legacy);
            canvas.Part(4, 0, 0, 8, 8, 8, 0, 0, 32, 0, back, true, 0.48);
        }
        return canvas.Pixels;
    }

    public static WriteableBitmap RenderPreview(SkinTexture texture, bool slim) =>
        CreateBitmap(new SkinTexture(PreviewWidth, PreviewHeight, RenderPixels(texture, slim)), premultiplied: true);

    // The Java cape atlas contains a 10 x 16 cloak and a single 10 x 20
    // wing. Project both models once, using the same texel rasterizer as skins.
    internal static SkinTexture RenderCape(SkinTexture texture)
    {
        if (texture.Width % 64 != 0 || texture.Height < texture.Width / 2)
            throw new InvalidDataException("Invalid cape texture dimensions.");
        const int height = 196;
        var canvas = new SkinCanvas(texture, height);
        canvas.Cape();
        canvas.Wings();
        return new SkinTexture(PreviewWidth, height, canvas.Pixels);
    }

    public static WriteableBitmap CreateBitmap(SkinTexture texture, bool premultiplied)
    {
        var bitmap = new WriteableBitmap(
            new PixelSize(texture.Width, texture.Height),
            new Vector(96, 96),
            PixelFormat.Bgra8888,
            premultiplied ? AlphaFormat.Premul : AlphaFormat.Unpremul);
        using (var framebuffer = bitmap.Lock())
        {
            int rowBytes = texture.Width * 4;
            for (int y = 0; y < texture.Height; y++)
            {
                Marshal.Copy(texture.Pixels, y * rowBytes,
                    IntPtr.Add(framebuffer.Address, y * framebuffer.RowBytes), rowBytes);
            }
        }
        return bitmap;
    }

    private static void DecodePass(byte[] raw, ref int offset, int passWidth, int passHeight,
        int startX, int startY, int stepX, int stepY, int bitsPerPixel, int bytesPerPixel,
        int colorType, int bitDepth, byte[]? palette, byte[]? transparency, byte[] pixels, int imageWidth)
    {
        int rowBytes = (int)(((long)passWidth * bitsPerPixel + 7) / 8);
        byte[] previous = new byte[rowBytes];
        byte[] current = new byte[rowBytes];
        for (int y = 0; y < passHeight; y++)
        {
            if (offset >= raw.Length)
                throw new InvalidDataException("PNG scanline is missing.");
            int filter = raw[offset++];
            if (offset + rowBytes > raw.Length)
                throw new InvalidDataException("PNG scanline is truncated.");
            Buffer.BlockCopy(raw, offset, current, 0, rowBytes);
            offset += rowBytes;
            Unfilter(filter, current, previous, bytesPerPixel);
            int destY = startY + y * stepY;
            for (int x = 0; x < passWidth; x++)
            {
                int destX = startX + x * stepX;
                WritePixel(current, x, colorType, bitDepth, palette, transparency, pixels,
                    (destY * imageWidth + destX) * 4);
            }
            (previous, current) = (current, previous);
        }
    }

    private static void Unfilter(int filter, byte[] row, byte[] previous, int bytesPerPixel)
    {
        switch (filter)
        {
            case 0:
                return;
            case 1:
                for (int i = bytesPerPixel; i < row.Length; i++)
                    row[i] = (byte)((row[i] + row[i - bytesPerPixel]) & 0xFF);
                return;
            case 2:
                for (int i = 0; i < row.Length; i++)
                    row[i] = (byte)((row[i] + previous[i]) & 0xFF);
                return;
            case 3:
                for (int i = 0; i < row.Length; i++)
                {
                    int left = i >= bytesPerPixel ? row[i - bytesPerPixel] : 0;
                    row[i] = (byte)((row[i] + ((left + previous[i]) >> 1)) & 0xFF);
                }
                return;
            case 4:
                for (int i = 0; i < row.Length; i++)
                {
                    int left = i >= bytesPerPixel ? row[i - bytesPerPixel] : 0;
                    int up = previous[i];
                    int upLeft = i >= bytesPerPixel ? previous[i - bytesPerPixel] : 0;
                    row[i] = (byte)((row[i] + Paeth(left, up, upLeft)) & 0xFF);
                }
                return;
            default:
                throw new InvalidDataException("Unsupported PNG filter.");
        }
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a);
        int pb = Math.Abs(p - b);
        int pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc)
            return a;
        if (pb <= pc)
            return b;
        return c;
    }

    private static void WritePixel(byte[] row, int x, int colorType, int bitDepth,
        byte[]? palette, byte[]? transparency, byte[] pixels, int outputOffset)
    {
        byte red = 0;
        byte green = 0;
        byte blue = 0;
        byte alpha = 255;
        switch (colorType)
        {
            case 0:
            {
                int sample = ReadSample(row, x, 0, 1, bitDepth);
                byte gray = ScaleSample(sample, bitDepth);
                if (transparency is { Length: >= 2 })
                {
                    int key = (transparency[0] << 8) | transparency[1];
                    if (sample == key)
                        alpha = 0;
                }
                red = gray;
                green = gray;
                blue = gray;
                break;
            }
            case 2:
            {
                int sr = ReadSample(row, x, 0, 3, bitDepth);
                int sg = ReadSample(row, x, 1, 3, bitDepth);
                int sb = ReadSample(row, x, 2, 3, bitDepth);
                if (transparency is { Length: >= 6 })
                {
                    int kr = (transparency[0] << 8) | transparency[1];
                    int kg = (transparency[2] << 8) | transparency[3];
                    int kb = (transparency[4] << 8) | transparency[5];
                    if (sr == kr && sg == kg && sb == kb)
                        alpha = 0;
                }
                red = ScaleSample(sr, bitDepth);
                green = ScaleSample(sg, bitDepth);
                blue = ScaleSample(sb, bitDepth);
                break;
            }
            case 3:
            {
                int index = ReadSample(row, x, 0, 1, bitDepth);
                if (palette is null || index < 0 || index * 3 + 2 >= palette.Length)
                    throw new InvalidDataException("Invalid PNG palette index.");
                red = palette[index * 3];
                green = palette[index * 3 + 1];
                blue = palette[index * 3 + 2];
                if (transparency is not null && index < transparency.Length)
                    alpha = transparency[index];
                break;
            }
            case 4:
            {
                int sample = ReadSample(row, x, 0, 2, bitDepth);
                int sampleAlpha = ReadSample(row, x, 1, 2, bitDepth);
                byte gray = ScaleSample(sample, bitDepth);
                red = gray;
                green = gray;
                blue = gray;
                alpha = ScaleSample(sampleAlpha, bitDepth);
                break;
            }
            case 6:
            {
                int sr = ReadSample(row, x, 0, 4, bitDepth);
                int sg = ReadSample(row, x, 1, 4, bitDepth);
                int sb = ReadSample(row, x, 2, 4, bitDepth);
                int sa = ReadSample(row, x, 3, 4, bitDepth);
                red = ScaleSample(sr, bitDepth);
                green = ScaleSample(sg, bitDepth);
                blue = ScaleSample(sb, bitDepth);
                alpha = ScaleSample(sa, bitDepth);
                break;
            }
            default:
                throw new InvalidDataException("Unsupported PNG color type.");
        }
        pixels[outputOffset] = blue;
        pixels[outputOffset + 1] = green;
        pixels[outputOffset + 2] = red;
        pixels[outputOffset + 3] = alpha;
    }

    private static int ReadSample(byte[] row, int x, int channel, int channels, int bitDepth)
    {
        if (bitDepth == 8)
            return row[x * channels + channel];
        if (bitDepth == 16)
        {
            int index = (x * channels + channel) * 2;
            return (row[index] << 8) | row[index + 1];
        }
        int bitIndex = (x * channels + channel) * bitDepth;
        int value = 0;
        for (int bit = 0; bit < bitDepth; bit++)
        {
            int position = bitIndex + bit;
            int byteIndex = position >> 3;
            int shift = 7 - (position & 7);
            value = (value << 1) | ((row[byteIndex] >> shift) & 1);
        }
        return value;
    }

    private static byte ScaleSample(int sample, int bitDepth)
    {
        if (bitDepth == 8)
            return (byte)sample;
        if (bitDepth == 16)
            return (byte)(sample >> 8);
        int max = (1 << bitDepth) - 1;
        return (byte)((sample * 255 + max / 2) / max);
    }

    private static long InterlacedLength(int width, int height, int bitsPerPixel)
    {
        ReadOnlySpan<int> startX = [0, 4, 0, 2, 0, 1, 0];
        ReadOnlySpan<int> startY = [0, 0, 4, 0, 2, 0, 1];
        ReadOnlySpan<int> stepX = [8, 8, 4, 4, 2, 2, 1];
        ReadOnlySpan<int> stepY = [8, 8, 8, 4, 4, 2, 2];
        long total = 0;
        for (int pass = 0; pass < 7; pass++)
        {
            int passWidth = width > startX[pass]
                ? (width - startX[pass] + stepX[pass] - 1) / stepX[pass]
                : 0;
            int passHeight = height > startY[pass]
                ? (height - startY[pass] + stepY[pass] - 1) / stepY[pass]
                : 0;
            if (passWidth <= 0 || passHeight <= 0)
                continue;
            long rowBytes = ((long)passWidth * bitsPerPixel + 7) / 8;
            total += (long)passHeight * (1 + rowBytes);
        }
        return total;
    }

    private static void ValidateColorType(int colorType, int bitDepth)
    {
        bool valid = colorType switch
        {
            0 => bitDepth is 1 or 2 or 4 or 8 or 16,
            2 => bitDepth is 8 or 16,
            3 => bitDepth is 1 or 2 or 4 or 8,
            4 => bitDepth is 8 or 16,
            6 => bitDepth is 8 or 16,
            _ => false
        };
        if (!valid)
            throw new InvalidDataException("Unsupported PNG color type or bit depth.");
    }

    private static uint[] CreateCrcTable()
    {
        uint[] table = new uint[256];
        for (int n = 0; n < table.Length; n++)
        {
            uint c = (uint)n;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte value in data)
            crc = CrcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }

    private sealed class SkinCanvas(SkinTexture texture, int canvasHeight = PreviewHeight)
    {
        private readonly SkinTexture _texture = texture;
        private readonly byte[] _pixels = new byte[PreviewWidth * canvasHeight * 4];
        public double OffsetX;
        public byte[] Pixels => _pixels;

        public void Part(double x, double y, double z, int w, int h, int d,
            int u, int v, int outerU, int outerV, bool back, bool outer, double inflate = 0.26)
        {
            Box(x, y, z, w, h, d, u, v, back, 0);
            if (outer)
                Box(x, y, z, w, h, d, outerU, outerV, back, inflate);
        }

        private void Box(double x, double y, double z, int w, int h, int d,
            int u, int v, bool back, double grow)
        {
            double left = x - grow;
            double top = y - grow;
            double front = z - grow;
            double sx = (w + 2 * grow) / w;
            double sy = (h + 2 * grow) / h;
            double sz = (d + 2 * grow) / d;
            Face(u + d, v, w, d, left, top, front,
                0.87 * sx, 0.27 * sx, 0.58 * sz, -0.31 * sz, back, 1.09);
            Face(back ? u : u + d + w, v + d, d, h, x + w + grow, top, front,
                0.58 * sz, -0.31 * sz, 0, sy, false, 0.78);
            Face(back ? u + 2 * d + w : u + d, v + d, w, h, left, top, front,
                0.87 * sx, 0.27 * sx, 0, sy);
        }

        // Orthographic camera just above and to one side of the back.
        private static readonly Vector Across = new(0.90, 0.13);
        private static readonly Vector Down = new(0, 0.96);
        private static readonly Vector Depth = new(0.43, -0.25);

        public void Cape()
        {
            const double zoom = 1.36;
            Vector across = Across * zoom, depth = Depth * zoom;
            var origin = new Point(2.6, 2.8);
            Project(1, 0, 10, 1, origin, across, depth, 1.12);
            // Fold over the shoulders, then fall nearly vertically at the hem.
            void Strip(int row, int rows, double slope, double light)
            {
                var down = Down * zoom - depth * slope;
                Project(11, row, 1, rows, origin + across * 10, depth, down, .68 * light);
                Project(1, row, 10, rows, origin, across, down, light);
                origin += down * rows;
            }
            Strip(1, 2, .38, 1.03);
            Strip(3, 4, .21, 1);
            Strip(7, 10, .04, .96);
        }

        public void Wings()
        {
            // Standing Java elytra. Each shoulder pivots separately. Pitch
            // around X first, then roll around Z in opposite directions.
            const double angle = Math.PI / 12;
            double sin = Math.Sin(angle), cos = Math.Cos(angle);
            const double yaw = Math.PI / 9, pitch = Math.PI / 20;
            var right = new Vector(Math.Cos(yaw), Math.Sin(yaw) * Math.Sin(pitch));
            var down = new Vector(0, Math.Cos(pitch));
            var back = new Vector(-Math.Sin(yaw), Math.Cos(yaw) * Math.Sin(pitch));
            var center = new Point(31.8, 3.9);
            int scale = _texture.Width / 64;
            bool HasFace(int u)
            {
                for (int y = 2 * scale; y < 22 * scale; y++)
                for (int x = u * scale; x < (u + 10) * scale; x++)
                    if (_texture.Pixels[(y * _texture.Width + x) * 4 + 3] != 0) return true;
                return false;
            }
            bool rear = HasFace(36);
            if (!rear && !HasFace(24)) return;
            foreach (int side in new[] { -1, 1 })
            {
                // The 10 x 20 x 2 texture wraps a box inflated by one unit.
                // U increases from the outside towards the spine on both backs.
                Vector x = right * (side * cos) - down * sin;
                Vector y = (right * (side * sin) + down * cos) * cos + back * sin;
                Vector z = back * cos - (right * (side * sin) + down * cos) * sin;
                Point shoulder = center + right * (side * 5) - back * 4;
                Point outer = shoulder + x - y + z * 3;
                Vector inward = x * -1.2, length = y * 1.1, depth = z * -2;
                // Preserve transparent cutouts, including the steps at the tips.
                // Only the actual box sides have thickness.
                Project(24, 0, 10, 2, outer + inward * 10 + depth * 2, -inward, -depth, 1.08);
                if (side > 0) Project(34, 2, 2, 20, outer + depth * 2, -depth, length, .77);
                else Project(22, 2, 2, 20, outer + inward * 10, depth, length, .77);
                // The mirrored back planes intersect at world X = 0. Where both
                // are opaque the nearer face changes at that seam, even in a
                // three-quarter view. A transparent pixel still reveals its mate.
                bool Behind(double u, double v) =>
                    5 + (1 - (rear ? u : 10 - u) * 1.2) * cos +
                    ((v * 1.1 - 1) * cos - 3 * sin) * sin < 0;
                Point start = rear ? outer : outer + inward * 10;
                Vector step = rear ? inward : -inward;
                Raster(rear ? 36 : 24, 2, 10, 20, start.X, start.Y, step.X, step.Y, length.X, length.Y,
                    false, side > 0 ? .89 : 1, side > 0 ? Behind : null);
            }
        }

        private void Project(int u, int v, int w, int h, Point origin, Vector across, Vector down, double light) =>
            Raster(u, v, w, h, origin.X, origin.Y, across.X, across.Y, down.X, down.Y, false, light);

        private void Face(int u, int v, int w, int h, double x, double y, double z,
            double ax, double ay, double bx, double by, bool rotate = false, double light = 1.0)
        {
            double tx = 0.87 * x + 0.58 * z + OffsetX;
            double ty = y + 0.27 * x - 0.31 * z + 5;
            Raster(u, v, w, h, tx, ty, ax, ay, bx, by, rotate, light);
        }

        private void Raster(int u, int v, int w, int h, double tx, double ty,
            double ax, double ay, double bx, double by, bool rotate, double light,
            Func<double,double,bool>? behind = null)
        {
            double det = ax * by - ay * bx;
            if (Math.Abs(det) < 1e-9)
                return;
            double x1 = tx + w * ax;
            double x2 = tx + h * bx;
            double x3 = x1 + h * bx;
            double y1 = ty + w * ay;
            double y2 = ty + h * by;
            double y3 = y1 + h * by;
            int left = Math.Max(0, (int)Math.Floor(PreviewZoom * Math.Min(Math.Min(tx, x1), Math.Min(x2, x3))));
            int right = Math.Min(PreviewWidth - 1,
                (int)Math.Ceiling(PreviewZoom * Math.Max(Math.Max(tx, x1), Math.Max(x2, x3))));
            int top = Math.Max(0, (int)Math.Floor(PreviewZoom * Math.Min(Math.Min(ty, y1), Math.Min(y2, y3))));
            int bottom = Math.Min(canvasHeight - 1,
                (int)Math.Ceiling(PreviewZoom * Math.Max(Math.Max(ty, y1), Math.Max(y2, y3))));
            int texelScale = Math.Max(1, _texture.Width / 64);
            int stride = _texture.Width * 4;
            for (int py = top; py <= bottom; py++)
            {
                double dy = (py + 0.5) / PreviewZoom - ty;
                for (int px = left; px <= right; px++)
                {
                    double dx = (px + 0.5) / PreviewZoom - tx;
                    double fx = (dx * by - dy * bx) / det;
                    double fy = (dy * ax - dx * ay) / det;
                    if (fx < 0 || fx >= w || fy < 0 || fy >= h)
                        continue;
                    int texelX = (int)Math.Floor(fx * texelScale);
                    int texelY = (int)Math.Floor(fy * texelScale);
                    if (rotate)
                    {
                        texelX = w * texelScale - 1 - texelX;
                        texelY = h * texelScale - 1 - texelY;
                    }
                    int sourceX = u * texelScale + texelX;
                    int sourceY = v * texelScale + texelY;
                    if (sourceX < 0 || sourceX >= _texture.Width ||
                        sourceY < 0 || sourceY >= _texture.Height)
                        continue;
                    int input = sourceY * stride + sourceX * 4;
                    int alpha = _texture.Pixels[input + 3];
                    if (alpha == 0)
                        continue;
                    int output = (py * PreviewWidth + px) * 4;
                    if (behind != null && _pixels[output + 3] == 255 && behind(fx, fy))
                        continue;
                    for (int channel = 0; channel < 3; channel++)
                    {
                        int color = (int)Math.Min(255.0, _texture.Pixels[input + channel] * light);
                        int blended = (color * alpha + _pixels[output + channel] * (255 - alpha)) / 255;
                        _pixels[output + channel] = (byte)Math.Min(255, blended);
                    }
                    _pixels[output + 3] = (byte)Math.Min(255,
                        alpha + _pixels[output + 3] * (255 - alpha) / 255);
                }
            }
        }
    }
}
