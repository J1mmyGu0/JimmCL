using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.Tls;
using Org.BouncyCastle.Tls.Crypto;
using Org.BouncyCastle.Tls.Crypto.Impl.BC;
using CertificateRequest = Org.BouncyCastle.Tls.CertificateRequest;

namespace JimmCL.Desktop.Social;

// Bouncy Castle performs the entire TLS 1.3 handshake, proof of possession
// and record protection. Its non-blocking API supports ephemeral app keys on
// Windows without installing a certificate or persisting keys in Schannel.
internal sealed class DirectWire(Stream socket, DirectWire.Identity local, Func<string, bool> isPaired, bool enrollment = false)
{
    static readonly ProtocolName Social = ProtocolName.AsUtf8Encoding("jimmcl-network/1");
    static readonly ProtocolName Pairing = ProtocolName.AsUtf8Encoding("jimmcl-network-join/1");
    ProtocolName Name => enrollment ? Pairing : Social;
    static readonly SignatureAndHashAlgorithm Signature = SignatureAndHashAlgorithm.rsa_pss_rsae_sha256;
    readonly SemaphoreSlim access = new(1);
    readonly byte[] input = new byte[8192];
    TlsProtocol tls = null!;
    bool trusted;

    internal sealed class Identity
    {
        readonly byte[] certificate;
        readonly AsymmetricKeyParameter key;
        public Identity(X509Certificate2 identity)
        {
            certificate = identity.RawData;
            using var rsa = identity.GetRSAPrivateKey() ?? throw new CryptographicException();
            byte[] bytes = rsa.ExportPkcs8PrivateKey();
            try { key = PrivateKeyFactory.CreateKey(bytes); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }

        public TlsCredentials Signer(TlsContext context)
        {
            var crypto = (BcTlsCrypto)context.Crypto;
            var chain = new Certificate([], [new CertificateEntry(crypto.CreateCertificate(certificate), null)]);
            return new BcDefaultTlsCredentialedSigner(new TlsCryptoParameters(context), crypto, key, chain, Signature);
        }
    }

    void Verify(Certificate chain)
    {
        if (chain.Length != 1) throw new TlsFatalAlert(AlertDescription.bad_certificate);
        using var cert = X509CertificateLoader.LoadCertificate(chain.GetCertificateAt(0).GetEncoded());
        if (DateTime.UtcNow < cert.NotBefore.ToUniversalTime() || DateTime.UtcNow > cert.NotAfter.ToUniversalTime() ||
            !isPaired(DirectTransport.Fingerprint(cert)))
            throw new TlsFatalAlert(AlertDescription.bad_certificate);
        trusted = true;
    }

    void Complete(TlsContext context)
    {
        var security = context.SecurityParameters;
        if (!trusted || security.IsResumedSession || !ProtocolVersion.TLSv13.Equals(security.NegotiatedVersion) ||
            !Name.Equals(security.ApplicationProtocol) ||
            security.LocalCertificate is not { Length: 1 } || security.PeerCertificate is not { Length: 1 })
            throw new TlsFatalAlert(AlertDescription.handshake_failure);
    }

    sealed class Server(DirectWire wire) : DefaultTlsServer(new BcTlsCrypto())
    {
        public override int GetMaxCertificateChainLength() => 1;
        public override int GetMaxHandshakeMessageSize() => 16384;
        protected override ProtocolVersion[] GetSupportedVersions() => [ProtocolVersion.TLSv13];
        protected override IList<ProtocolName> GetProtocolNames() => [wire.Name];
        public override TlsCredentials GetCredentials() => wire.Signer(m_context);
        public override CertificateRequest GetCertificateRequest() => new([], [Signature], null, null);
        public override void NotifyClientCertificate(Certificate certificate) => wire.Verify(certificate);
        public override void NotifyHandshakeComplete() { base.NotifyHandshakeComplete(); wire.Complete(m_context); }
    }

    TlsCredentials Signer(TlsContext context) => local.Signer(context);

    sealed class Client(DirectWire wire) : DefaultTlsClient(new BcTlsCrypto()), TlsAuthentication
    {
        public override int GetMaxCertificateChainLength() => 1;
        public override int GetMaxHandshakeMessageSize() => 16384;
        protected override ProtocolVersion[] GetSupportedVersions() => [ProtocolVersion.TLSv13];
        protected override IList<ProtocolName> GetProtocolNames() => [wire.Name];
        public override TlsAuthentication GetAuthentication() => this;
        public void NotifyServerCertificate(TlsServerCertificate server) => wire.Verify(server.Certificate);
        public TlsCredentials GetClientCredentials(CertificateRequest request)
        {
            if (!wire.trusted || !request.SupportedSignatureAlgorithms.Contains(Signature))
                throw new TlsFatalAlert(AlertDescription.handshake_failure);
            return wire.Signer(m_context);
        }
        public override void NotifyHandshakeComplete() { base.NotifyHandshakeComplete(); wire.Complete(m_context); }
    }

    public async Task Authenticate(bool dialing, CancellationToken token)
    {
        if (dialing)
        {
            var client = new TlsClientProtocol();
            tls = client;
            client.Connect(new Client(this));
        }
        else
        {
            var server = new TlsServerProtocol();
            tls = server;
            server.Accept(new Server(this));
        }
        await Flush(token);
        while (!tls.IsConnected) await Pump(token);
    }

    // There is one network reader and one writer. Serialize TLS operations
    // and their output together, but never hold the lock waiting for input.
    async Task Pump(CancellationToken token)
    {
        if (tls.IsClosed) throw new EndOfStreamException();
        int count = await socket.ReadAsync(input, token);
        if (count == 0) throw new EndOfStreamException();
        await access.WaitAsync(token);
        try
        {
            tls.OfferInput(input, 0, count);
            await Flush(token);
            if (tls.IsClosed) throw new EndOfStreamException();
        }
        finally { access.Release(); }
    }

    async Task Flush(CancellationToken token)
    {
        int count = tls.GetAvailableOutputBytes();
        if (count == 0) return;
        byte[] output = new byte[count];
        int n = tls.ReadOutput(output, 0, count);
        await socket.WriteAsync(output.AsMemory(0, n), token);
    }

    public async Task WriteAsync(byte[] data, CancellationToken token)
    {
        await access.WaitAsync(token);
        try
        {
            tls.WriteApplicationData(data, 0, data.Length);
            await Flush(token);
        }
        finally { access.Release(); }
    }

    public async Task ReadExactlyAsync(byte[] data, CancellationToken token)
    {
        int offset = 0;
        while (offset < data.Length)
        {
            await access.WaitAsync(token);
            try { offset += tls.ReadInput(data, offset, data.Length - offset); }
            finally { access.Release(); }
            if (offset < data.Length) await Pump(token);
        }
    }
}
