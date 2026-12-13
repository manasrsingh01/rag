using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using LocalRag.Infrastructure;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;

namespace LocalRag.Api;

/// <summary>Encrypts the keys that protect the sign-in cookie, with a key from the key store.</summary>
internal sealed class CookieKeyEncryptor(KeyStore keys) : IXmlEncryptor
{
    public EncryptedXmlInfo Encrypt(XElement plaintextElement)
    {
        var plain = Encoding.UTF8.GetBytes(plaintextElement.ToString(SaveOptions.DisableFormatting));
        var sealedBytes = new byte[12 + plain.Length + 16];
        RandomNumberGenerator.Fill(sealedBytes.AsSpan(0, 12));
        using var aes = new AesGcm(CookieKeyDecryptor.Key(keys), 16);
        aes.Encrypt(sealedBytes.AsSpan(0, 12), plain, sealedBytes.AsSpan(12, plain.Length), sealedBytes.AsSpan(12 + plain.Length));
        return new(new XElement("localRagKey", Convert.ToBase64String(sealedBytes)), typeof(CookieKeyDecryptor));
    }
}

/// <summary>Created by the framework, which passes only the services.</summary>
internal sealed class CookieKeyDecryptor(IServiceProvider services) : IXmlDecryptor
{
    public XElement Decrypt(XElement encryptedElement)
    {
        var sealedBytes = Convert.FromBase64String(encryptedElement.Value);
        var plain = new byte[sealedBytes.Length - 28];
        using var aes = new AesGcm(Key(services.GetRequiredService<KeyStore>()), 16);
        aes.Decrypt(sealedBytes.AsSpan(0, 12), sealedBytes.AsSpan(12, plain.Length), sealedBytes.AsSpan(12 + plain.Length), plain);
        return XElement.Parse(Encoding.UTF8.GetString(plain));
    }

    internal static byte[] Key(KeyStore keys) => SHA256.HashData(Encoding.UTF8.GetBytes(keys.Get(KeyStore.Cookies)));
}
