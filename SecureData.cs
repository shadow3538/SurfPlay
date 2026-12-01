using System.Text;
using System.Security.Cryptography;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;

namespace SurfPlay;

public static class SecureData
{
    const string Alias = "SurfPlayDataKey";
    const string Prefix = "SPENC1:";
    static readonly object Gate = new();
    static IKey? _key;

    static IKey? GetKey()
    {
        if (_key != null) return _key;
        lock (Gate)
        {
            if (_key != null) return _key;
            try
            {
                var store = KeyStore.GetInstance("AndroidKeyStore")!;
                store.Load(null);
                if (store.ContainsAlias(Alias)) { _key = store.GetKey(Alias, null) as IKey; return _key; }
                var generator = KeyGenerator.GetInstance(Android.Security.Keystore.KeyProperties.KeyAlgorithmAes, "AndroidKeyStore")!;
                var spec = new Android.Security.Keystore.KeyGenParameterSpec.Builder(Alias,
                        Android.Security.Keystore.KeyStorePurpose.Encrypt | Android.Security.Keystore.KeyStorePurpose.Decrypt)
                    .SetBlockModes(Android.Security.Keystore.KeyProperties.BlockModeGcm)!
                    .SetEncryptionPaddings(Android.Security.Keystore.KeyProperties.EncryptionPaddingNone)!
                    .SetKeySize(256)!
                    .Build();
                generator.Init(spec);
                _key = generator.GenerateKey() as IKey;
                return _key;
            }
            catch { return null; }
        }
    }

    public static void Warm() => GetKey();
    public static bool IsProtected(string? value) => value?.StartsWith(Prefix, StringComparison.Ordinal) == true;

    public static string Protect(string plain)
    {
        try
        {
            var key = GetKey() ?? throw new CryptographicException("Android Keystore key is unavailable.");
            var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
            cipher.Init(Javax.Crypto.CipherMode.EncryptMode, key);
            var iv = cipher.GetIV()!;
            var data = cipher.DoFinal(Encoding.UTF8.GetBytes(plain ?? string.Empty))!;
            var all = new byte[iv.Length + data.Length];
            Buffer.BlockCopy(iv, 0, all, 0, iv.Length);
            Buffer.BlockCopy(data, 0, all, iv.Length, data.Length);
            return Prefix + Convert.ToBase64String(all);
        }
        catch (Exception ex)
        {
            throw new CryptographicException("Sensitive data was not saved because encryption failed.", ex);
        }
    }

    public static string Unprotect(string text)
    {
        if (string.IsNullOrEmpty(text) || !text.StartsWith(Prefix, StringComparison.Ordinal)) return text;
        try
        {
            var key = GetKey();
            if (key == null) return "";
            var all = Convert.FromBase64String(text[Prefix.Length..]);
            const int ivLength = 12;
            var iv = all[..ivLength];
            var data = all[ivLength..];
            var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
            cipher.Init(Javax.Crypto.CipherMode.DecryptMode, key, new GCMParameterSpec(128, iv));
            return Encoding.UTF8.GetString(cipher.DoFinal(data)!);
        }
        catch { return ""; }
    }
}

