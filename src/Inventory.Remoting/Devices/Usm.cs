using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Inventory.Core.Abstractions;

namespace Inventory.Remoting.Devices;

/// <summary>
/// User-based Security Model von SNMPv3: Schlüssel aus Passwörtern (RFC 3414 A.2, RFC 7860), Prüfsumme (HMAC) und
/// Verschlüsselung mit DES-CBC (RFC 3414) oder AES-CFB (RFC 3826; 192/256 Bit mit der Schlüsselverlängerung nach Blumenthal).
/// </summary>
internal static class Usm
{
    private const int PasswordExpansion = 1_048_576;

    private static HashAlgorithmName Hash(SnmpAuthProtocol auth) => auth switch
    {
        SnmpAuthProtocol.Md5 => HashAlgorithmName.MD5,
        SnmpAuthProtocol.Sha1 => HashAlgorithmName.SHA1,
        SnmpAuthProtocol.Sha256 => HashAlgorithmName.SHA256,
        SnmpAuthProtocol.Sha384 => HashAlgorithmName.SHA384,
        SnmpAuthProtocol.Sha512 => HashAlgorithmName.SHA512,
        _ => throw new ArgumentOutOfRangeException(nameof(auth), auth, null),
    };

    /// <summary>Länge der gekürzten Prüfsumme im Paket (HMAC-96 bei MD5 und SHA-1, RFC 7860 bei SHA-2).</summary>
    public static int DigestLength(SnmpAuthProtocol auth) => auth switch
    {
        SnmpAuthProtocol.Md5 or SnmpAuthProtocol.Sha1 => 12,
        SnmpAuthProtocol.Sha256 => 24,
        SnmpAuthProtocol.Sha384 => 32,
        SnmpAuthProtocol.Sha512 => 48,
        _ => 0,
    };

    /// <summary>Schlüssel für eine Engine: das Passwort auf 1 MB wiederholt gehasht, dann mit der Engine-ID lokalisiert.</summary>
    public static byte[] LocalizedKey(SnmpAuthProtocol auth, string password, byte[] engineId) =>
        LocalizedKey(auth, Encoding.UTF8.GetBytes(password), engineId);

    private static byte[] LocalizedKey(SnmpAuthProtocol auth, byte[] secret, byte[] engineId)
    {
        if (secret.Length == 0)
            throw new ArgumentException("The password must not be empty.", nameof(secret));
        using var hash = IncrementalHash.CreateHash(Hash(auth));
        var block = new byte[64];
        var index = 0;
        for (var done = 0; done < PasswordExpansion; done += block.Length)
        {
            for (var i = 0; i < block.Length; i++)
                block[i] = secret[index++ % secret.Length];
            hash.AppendData(block);
        }
        var ku = hash.GetHashAndReset();
        hash.AppendData(ku);
        hash.AppendData(engineId);
        hash.AppendData(ku);
        return hash.GetHashAndReset();
    }

    /// <summary>Schlüssel für die Verschlüsselung: aus dem Passwort mit dem Hash der Authentifizierung, verlängert, wo er zu kurz ist.</summary>
    public static byte[] PrivacyKey(SnmpAuthProtocol auth, SnmpPrivProtocol privacy, string password, byte[] engineId)
    {
        var key = LocalizedKey(auth, password, engineId);
        var needed = privacy switch
        {
            SnmpPrivProtocol.Des or SnmpPrivProtocol.Aes128 => 16,
            SnmpPrivProtocol.Aes192 or SnmpPrivProtocol.Aes192Cisco => 24,
            SnmpPrivProtocol.Aes256 or SnmpPrivProtocol.Aes256Cisco => 32,
            _ => throw new ArgumentOutOfRangeException(nameof(privacy), privacy, null),
        };
        var reeder = privacy is SnmpPrivProtocol.Aes192Cisco or SnmpPrivProtocol.Aes256Cisco;
        var last = key;
        while (key.Length < needed)
        {
            // Blumenthal: Kul' = Kul || H(Kul). Reeder: das letzte Stück dient als Passwort für einen weiteren lokalisierten Schlüssel.
            last = reeder ? LocalizedKey(auth, last, engineId) : CryptographicOperations.HashData(Hash(auth), key);
            key = [.. key, .. last];
        }
        return key[..needed];
    }

    /// <summary>Prüfsumme über die ganze Nachricht (mit Nullen an ihrer eigenen Stelle), gekürzt.</summary>
    public static byte[] Sign(SnmpAuthProtocol auth, byte[] key, byte[] message)
    {
        byte[] full = auth switch
        {
            SnmpAuthProtocol.Md5 => HMACMD5.HashData(key, message),
            SnmpAuthProtocol.Sha1 => HMACSHA1.HashData(key, message),
            SnmpAuthProtocol.Sha256 => HMACSHA256.HashData(key, message),
            SnmpAuthProtocol.Sha384 => HMACSHA384.HashData(key, message),
            SnmpAuthProtocol.Sha512 => HMACSHA512.HashData(key, message),
            _ => throw new ArgumentOutOfRangeException(nameof(auth), auth, null),
        };
        return full[..DigestLength(auth)];
    }

    /// <summary>Verschlüsselt den ScopedPDU; <paramref name="salt"/> kommt als msgPrivacyParameters ins Paket.</summary>
    public static byte[] Encrypt(SnmpPrivProtocol privacy, byte[] key, int boots, int time, ulong counter, byte[] plain, out byte[] salt)
    {
        if (privacy == SnmpPrivProtocol.Des)
        {
            salt = new byte[8];
            BinaryPrimitives.WriteInt32BigEndian(salt, boots);
            BinaryPrimitives.WriteUInt32BigEndian(salt.AsSpan(4), (uint)counter);
            // Auf ganze Blöcke auffüllen; der Empfänger liest nur bis zum Ende der BER-Struktur.
            var padded = new byte[(plain.Length + 7) / 8 * 8];
            plain.CopyTo(padded, 0);
            using var des = DES.Create();
            des.Key = key[..8];
            return des.EncryptCbc(padded, DesIv(key, salt), PaddingMode.None);
        }
        salt = new byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(salt, counter);
        return AesCfb(key, AesIv(boots, time, salt), plain, encrypt: true);
    }

    public static byte[] Decrypt(SnmpPrivProtocol privacy, byte[] key, int boots, int time, byte[] salt, byte[] encrypted)
    {
        if (salt.Length != 8)
            throw new CryptographicException("Invalid privacy parameters.");
        if (privacy == SnmpPrivProtocol.Des)
        {
            if (encrypted.Length % 8 != 0)
                throw new CryptographicException("Invalid DES block length.");
            using var des = DES.Create();
            des.Key = key[..8];
            return des.DecryptCbc(encrypted, DesIv(key, salt), PaddingMode.None);
        }
        return AesCfb(key, AesIv(boots, time, salt), encrypted, encrypt: false);
    }

    private static byte[] DesIv(byte[] key, byte[] salt)
    {
        var iv = key[8..16];
        for (var i = 0; i < 8; i++)
            iv[i] ^= salt[i];
        return iv;
    }

    private static byte[] AesIv(int boots, int time, byte[] salt)
    {
        var iv = new byte[16];
        BinaryPrimitives.WriteInt32BigEndian(iv, boots);
        BinaryPrimitives.WriteInt32BigEndian(iv.AsSpan(4), time);
        salt.CopyTo(iv, 8);
        return iv;
    }

    /// <summary>AES-CFB mit 128 Bit Rückkopplung und ohne Auffüllen (der letzte Block darf kürzer sein).</summary>
    private static byte[] AesCfb(byte[] key, byte[] iv, byte[] input, bool encrypt)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        var output = new byte[input.Length];
        var feedback = iv;
        for (var offset = 0; offset < input.Length; offset += 16)
        {
            var stream = aes.EncryptEcb(feedback, PaddingMode.None);
            var count = Math.Min(16, input.Length - offset);
            for (var i = 0; i < count; i++)
                output[offset + i] = (byte)(input[offset + i] ^ stream[i]);
            if (count == 16)
                feedback = (encrypt ? output : input)[offset..(offset + 16)];
        }
        return output;
    }
}
