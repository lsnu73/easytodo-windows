using System.Security.Cryptography;

namespace easyTodo.App.Ai;

/// <summary>
/// API Key 加密（开发文档 8.3）：AES-256-GCM 认证加密。
/// apiKeyCipher = base64(nonce(12B) + 密文 + tag(16B))，nonce 每次加密随机生成。
/// 主密钥只存 Windows 凭据管理器（账户 easytodo/crypto-key），配置文件可备份同步而无泄漏风险。
/// </summary>
public static class ApiKeyCipher
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    public static string Encrypt(string plaintext, byte[] masterKey)
    {
        var nonce = new byte[NonceSize];
        RandomNumberGenerator.Fill(nonce);

        var plainBytes = System.Text.Encoding.UTF8.GetBytes(plaintext);
        var cipherBytes = new byte[plainBytes.Length];
        var tag = new byte[TagSize];

        using var aes = new AesGcm(masterKey, TagSize);
        aes.Encrypt(nonce, plainBytes, cipherBytes, tag);

        var payload = new byte[NonceSize + cipherBytes.Length + TagSize];
        Buffer.BlockCopy(nonce, 0, payload, 0, NonceSize);
        Buffer.BlockCopy(cipherBytes, 0, payload, NonceSize, cipherBytes.Length);
        Buffer.BlockCopy(tag, 0, payload, NonceSize + cipherBytes.Length, TagSize);
        return Convert.ToBase64String(payload);
    }

    /// <summary>解密；密文被篡改/主密钥不符（GCM tag 校验失败）→ CryptographicException，由调用方捕获标记。</summary>
    public static string Decrypt(string cipherBase64, byte[] masterKey)
    {
        var payload = Convert.FromBase64String(cipherBase64);
        if (payload.Length < NonceSize + TagSize)
            throw new CryptographicException("密文长度不足");

        var nonce = payload[..NonceSize];
        var cipherBytes = payload[NonceSize..^TagSize];
        var tag = payload[^TagSize..];
        var plainBytes = new byte[cipherBytes.Length];

        using var aes = new AesGcm(masterKey, TagSize);
        aes.Decrypt(nonce, cipherBytes, tag, plainBytes);
        return System.Text.Encoding.UTF8.GetString(plainBytes);
    }

    public static byte[] GenerateMasterKey()
    {
        var key = new byte[32];
        RandomNumberGenerator.Fill(key);
        return key;
    }
}
