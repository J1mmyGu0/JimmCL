using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using JimmCL.Desktop.Platform;

namespace JimmCL.Desktop.Social;

// The profile and archives are outside the settings, backup and portable-pack allowlists.
// The OS vault contains the AES key and the device's private certificate.
internal sealed class SocialStorage : IDisposable
{
    const string FileName = "social-v1.bin";
    const int MaxProfile = 1024 * 1024;
    internal const int MaxArchive = 1536 * 1024;
    const int KeySize = 32, IdSize = 16, NonceSize = 12, TagSize = 16;
    const int Header = IdSize + NonceSize + TagSize;
    const int ArchiveHeader = NonceSize + TagSize;
    readonly string path;
    readonly FileStream lease;
    readonly AesGcm cipher;
    readonly AesGcm archiveCipher;
    readonly byte[] id;
    bool fresh;
    internal X509Certificate2 Identity { get; }

    SocialStorage(string path, FileStream lease, byte[] id, bool fresh, byte[] secret)
    {
        this.path = path;
        this.lease = lease;
        this.id = id;
        this.fresh = fresh;
        if (secret.Length <= KeySize) throw new CryptographicException();
        // The TLS library imports the RSA key in memory. macOS requires its
        // temporary keychain even for a private key that will not be persisted.
        var flags = X509KeyStorageFlags.Exportable;
        if (!OperatingSystem.IsMacOS()) flags |= X509KeyStorageFlags.EphemeralKeySet;
        Identity = X509CertificateLoader.LoadPkcs12(secret.AsSpan(KeySize), default, flags);
        Span<byte> archiveKey = stackalloc byte[KeySize];
        try
        {
            using var rsa = Identity.GetRSAPrivateKey();
            if (rsa is not { KeySize: >= 2048 }) throw new CryptographicException();
            cipher = new AesGcm(secret.AsSpan(0, KeySize), TagSize);
            // A separate key and cipher let the archive worker run during profile saves.
            HKDF.DeriveKey(HashAlgorithmName.SHA256, secret.AsSpan(0, KeySize), archiveKey,
                salt: id, info: "JimmCL/social-archive/v1"u8);
            archiveCipher = new AesGcm(archiveKey, TagSize);
        }
        catch { cipher?.Dispose(); Identity.Dispose(); throw; }
        finally { CryptographicOperations.ZeroMemory(archiveKey); }
    }

    internal static bool Exists(string data) => File.Exists(Path.Combine(data, FileName));

    // RSA generation and OS vault operations can block. Hold the lease until
    // shutdown so a second process cannot replace a live profile or identity.
    internal static Task<SocialStorage> OpenAsync(DesktopContext ctx) => Task.Run(async () =>
    {
        string data = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ctx.Data));
        string path = Path.Combine(data, FileName);
        var lease = new FileStream(Path.Combine(data, "social-v1.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        try
        {
            var id = new byte[IdSize];
            bool fresh = false;
            try
            {
                using var file = File.OpenRead(path);
                CheckedLength(file);
                file.ReadExactly(id);
            }
            catch (FileNotFoundException)
            {
                fresh = true;
                RandomNumberGenerator.Fill(id);
            }

            // Scope system keyrings to this directory and use a fresh random
            // slot for a new profile. A missing vault entry never resets an
            // existing identity. Never use CredentialVault's session cache to
            // prove that an OS keyring write succeeded.
            string scope = OperatingSystem.IsWindows() ? data.ToUpperInvariant() : data;
            string name = "social-v1-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scope)))
                + "-" + Convert.ToHexString(id);
            if (fresh && !await new CredentialVault(data).SaveAsync(name, CreateSecret()))
                throw new CryptographicException("The social identity could not be saved.");
            string? value = await new CredentialVault(data).ReadAsync(name);
            if (value is not { Length: > 0 and <= 32768 })
                throw new CryptographicException("The social identity is unavailable.");
            byte[] secret = Convert.FromBase64String(value);
            try { return new SocialStorage(path, lease, id, fresh, secret); }
            finally { CryptographicOperations.ZeroMemory(secret); }
        }
        catch { lease.Dispose(); throw; }
    });

    static string CreateSecret()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=JimmCL Social", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            [new Oid("1.3.6.1.5.5.7.3.1"), new Oid("1.3.6.1.5.5.7.3.2")], false));
        var now = DateTimeOffset.UtcNow;
        using var cert = request.CreateSelfSigned(now.AddDays(-1), now.AddYears(10));
        byte[] pfx = cert.Export(X509ContentType.Pkcs12);
        byte[] secret = new byte[KeySize + pfx.Length];
        try
        {
            RandomNumberGenerator.Fill(secret.AsSpan(0, KeySize));
            pfx.CopyTo(secret, KeySize);
            return Convert.ToBase64String(secret);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pfx);
            CryptographicOperations.ZeroMemory(secret);
        }
    }

    static int CheckedLength(FileStream file)
    {
        long length = file.Length;
        if (length is <= Header or > Header + MaxProfile) throw new InvalidDataException();
        return (int)length;
    }

    internal SocialProfile? Read()
    {
        if (fresh) return null;
        using var file = File.OpenRead(path);
        var data = new byte[CheckedLength(file)];
        file.ReadExactly(data);
        if (!data.AsSpan(0, IdSize).SequenceEqual(id)) throw new InvalidDataException();
        byte[] json = new byte[data.Length - Header];
        try
        {
            cipher.Decrypt(data.AsSpan(IdSize, NonceSize), data.AsSpan(Header),
                data.AsSpan(IdSize + NonceSize, TagSize), json, id);
            return JsonSerializer.Deserialize<SocialProfile>(json) ?? throw new InvalidDataException();
        }
        finally { CryptographicOperations.ZeroMemory(json); }
    }

    internal void Save(SocialProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(profile);
        try
        {
            if (json.Length > MaxProfile) throw new InvalidDataException();
            var data = new byte[Header + json.Length];
            id.CopyTo(data, 0);
            var nonce = data.AsSpan(IdSize, NonceSize);
            RandomNumberGenerator.Fill(nonce);
            cipher.Encrypt(nonce, json, data.AsSpan(Header), data.AsSpan(IdSize + NonceSize, TagSize), id);
            LocalState.Write(path, data);
            fresh = false;
        }
        finally { CryptographicOperations.ZeroMemory(json); }
    }

    (string Path, byte[] Context) ArchiveLocation(Guid network, string pin)
    {
        ArgumentNullException.ThrowIfNull(pin);
        if (pin.Length > 64 || !pin.All(char.IsAscii)) throw new InvalidDataException();
        byte[] context = [.. id, .. network.ToByteArray(), .. Encoding.ASCII.GetBytes(pin)];
        string digest = Convert.ToHexString(SHA256.HashData(context));
        return (Path.Combine(Path.GetDirectoryName(path)!, $"social-archive-v1-{digest}.bin"), context);
    }

    // The caller serializes archive operations, clears plaintext buffers and drains
    // pending work before disposal. Only an absent archive represents empty history.
    internal byte[]? ReadArchive(Guid network, string pin)
    {
        var (fileName, context) = ArchiveLocation(network, pin);
        byte[] data;
        try
        {
            using var file = File.OpenRead(fileName);
            long length = file.Length;
            if (length is <= ArchiveHeader or > ArchiveHeader + MaxArchive) throw new InvalidDataException();
            data = new byte[(int)length];
            file.ReadExactly(data);
        }
        catch (FileNotFoundException) { return null; }

        byte[] json = new byte[data.Length - ArchiveHeader];
        try
        {
            archiveCipher.Decrypt(data.AsSpan(0, NonceSize), data.AsSpan(ArchiveHeader),
                data.AsSpan(NonceSize, TagSize), json, context);
            return json;
        }
        catch { CryptographicOperations.ZeroMemory(json); throw; }
    }

    internal void WriteArchive(Guid network, string pin, byte[] json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (json.Length is 0 or > MaxArchive) throw new InvalidDataException();
        var (fileName, context) = ArchiveLocation(network, pin);
        var data = new byte[ArchiveHeader + json.Length];
        var nonce = data.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        archiveCipher.Encrypt(nonce, json, data.AsSpan(ArchiveHeader), data.AsSpan(NonceSize, TagSize), context);
        LocalState.Write(fileName, data);
    }

    public void Dispose()
    {
        archiveCipher.Dispose();
        cipher.Dispose();
        Identity.Dispose();
        lease.Dispose();
    }
}
