// 凭证保护声明 / Credential Notice
// 本文件涉及访问「构筑者·模组库」只读 API 的客户端凭证逻辑。
// 未经授权，禁止对本客户端进行逆向工程、内存转储、抓包重放，
// 或以任何方式提取、传播上述凭证；禁止将提取结果用于未授权访问、
// 批量抓取或规避服务端限流。违反者需自行承担由此产生的全部后果。
// 说明：本声明为告知性条款，不构成技术防护；
// 凭证安全最终由服务端鉴权与限流保证。
//
// 技术说明：这里只是“静态回退凭证”，拆成三段字节表并做异或混淆，仅在请求时
// 临时还原，不写日志、不进异常消息。它只能提高直接字符串搜索/静态扫描的成本，
// 无法阻止有决心的逆向分析；首选方案仍是服务端签发的短期匿名令牌（见 BuilderApi.cs）。

using System.Security.Cryptography;
using System.Text;

namespace JimmCL.Desktop.ResourcesUi;

internal static class BuilderCredential
{
    private static ReadOnlySpan<byte> Part1 => [0x9E, 0x07, 0x55, 0xAD, 0x01, 0xC7, 0x7B, 0x10, 0x18, 0x71, 0x90, 0xAA, 0xF2, 0x28, 0x56, 0xCE];
    private static ReadOnlySpan<byte> Part2 => [0xD7, 0x88, 0x3E, 0x94, 0x6B, 0x6F, 0x95, 0x9A, 0x90, 0x7A, 0x9C, 0xF2, 0x2D, 0x9B, 0xEF, 0x6E];
    private static ReadOnlySpan<byte> Part3 => [0x11, 0x4D, 0xB6, 0x2B, 0xF5, 0x02, 0x9F, 0x10, 0xEB, 0xFF, 0x9C, 0xFB, 0xE0, 0xE2, 0x43, 0xC0];

    private static byte Mask(int index, int stage) =>
        (byte)(((index * (73 + stage * 58) + (0x5A + stage * 17)) ^
               (0xA5 + index * (29 + stage * 12) + stage * 53)) & 0xFF);

    internal static bool Available => Part1.Length == 16 && Part2.Length == 16 && Part3.Length == 16;

    internal static string? Reveal()
    {
        if (Part1.Length != 16 || Part2.Length != 16 || Part3.Length != 16) return null;
        byte[] buffer = new byte[48];
        for (int i = 0; i < 16; i++)
        {
            buffer[i] = (byte)(Part1[i] ^ Mask(i, 0));
            buffer[16 + i] = (byte)(Part2[i] ^ Mask(i, 1));
            buffer[32 + i] = (byte)(Part3[i] ^ Mask(i, 2));
        }
        string value = Encoding.UTF8.GetString(buffer);
        CryptographicOperations.ZeroMemory(buffer);
        return value;
    }
}