using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace KulaklikBagla.Services
{
    /// <summary>
    /// iPhone Safari mikrofonu yalnızca HTTPS sayfalarda verir. Bu sınıf, köprü için
    /// bilgisayarda kalıcı bir "kök" sertifika ve o anki yerel IP'ye özel bir sunucu sertifikası üretir.
    /// Kök sertifika iPhone'a bir kez yüklenip güvenilirse uyarı bir daha çıkmaz.
    /// </summary>
    public static class CertService
    {
        private static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KulaklikBagla");
        private static string RootPath => Path.Combine(Dir, "kok-sertifika.pfx");
        private static string LeafPath => Path.Combine(Dir, "sunucu-sertifika.pfx");

        /// <summary>iPhone'a yüklenecek kök sertifika (yalnızca açık anahtar, .cer).</summary>
        public static byte[] RootCer { get; private set; }

        public static X509Certificate2 GetServerCertificate(string ip)
        {
            Directory.CreateDirectory(Dir);
            var root = LoadOrCreateRoot();
            RootCer = root.Export(X509ContentType.Cert);

            // Mevcut sunucu sertifikası bu IP için geçerliyse onu kullan
            try
            {
                if (File.Exists(LeafPath))
                {
                    var leaf = new X509Certificate2(File.ReadAllBytes(LeafPath), (string)null, X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
                    bool sameIssuer = leaf.Issuer == root.Subject;
                    bool valid = leaf.NotAfter > DateTime.Now.AddDays(7);
                    bool hasIp = leaf.Extensions.OfType<X509Extension>()
                        .Where(e => e.Oid?.Value == "2.5.29.17")
                        .Any(e => e.Format(false).Replace(" ", "").Contains("=" + ip + ","));
                    if (sameIssuer && valid && hasIp) return leaf;
                }
            }
            catch { }

            using (var key = RSA.Create(2048))
            {
                var req = new CertificateRequest("CN=Kulaklik Bagla Kopru " + ip, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                var san = new SubjectAlternativeNameBuilder();
                san.AddIpAddress(IPAddress.Parse(ip));
                san.AddDnsName("localhost");
                req.CertificateExtensions.Add(san.Build());
                req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
                req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
                req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));
                req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));

                var serial = new byte[12];
                RandomNumberGenerator.Fill(serial);
                serial[0] &= 0x7F;
                // Apple, sunucu sertifikalarında en fazla 825 gün kabul eder
                var notAfter = DateTimeOffset.Now.AddDays(800);
                if (notAfter > root.NotAfter) notAfter = root.NotAfter.AddDays(-1);
                using (var signed = req.Create(root, DateTimeOffset.Now.AddDays(-1), notAfter, serial))
                using (var withKey = signed.CopyWithPrivateKey(key))
                {
                    var pfx = withKey.Export(X509ContentType.Pfx);
                    try { File.WriteAllBytes(LeafPath, pfx); } catch { }
                    return new X509Certificate2(pfx, (string)null, X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
                }
            }
        }

        private static X509Certificate2 LoadOrCreateRoot()
        {
            try
            {
                if (File.Exists(RootPath))
                {
                    var c = new X509Certificate2(File.ReadAllBytes(RootPath), (string)null, X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
                    if (c.HasPrivateKey && c.NotAfter > DateTime.Now.AddDays(30)) return c;
                }
            }
            catch { }

            using (var key = RSA.Create(2048))
            {
                var req = new CertificateRequest("CN=Kulaklik Bagla Yerel Sertifika, O=Kulaklik Bagla", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
                req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign | X509KeyUsageFlags.DigitalSignature, true));
                req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));
                using (var cert = req.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(10)))
                {
                    var pfx = cert.Export(X509ContentType.Pfx);
                    try { File.WriteAllBytes(RootPath, pfx); } catch { }
                    return new X509Certificate2(pfx, (string)null, X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
                }
            }
        }
    }
}
