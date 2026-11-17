using System.Security.Cryptography;
using easyTodo.App.Ai;
using Shouldly;
using Xunit;

namespace easyTodo.Ai.Tests;

/// <summary>ApiKeyCipher 密文往返 / 篡改检测（开发文档 8.7 清单 9–11；凭据管理器部分不进单测，见已知限制）。</summary>
public class ApiKeyCipherTests
{
    [Fact]
    public void Roundtrip_restores_plaintext()
    {
        var key = ApiKeyCipher.GenerateMasterKey();
        var cipher = ApiKeyCipher.Encrypt("sk-abc123", key);

        ApiKeyCipher.Decrypt(cipher, key).ShouldBe("sk-abc123");
    }

    [Fact]
    public void Cipher_does_not_contain_plaintext()
    {
        var key = ApiKeyCipher.GenerateMasterKey();
        var cipher = ApiKeyCipher.Encrypt("sk-secret-plaintext", key);

        System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(cipher)).ShouldNotContain("sk-secret-plaintext");
    }

    [Fact]
    public void Tampered_cipher_fails_gcm_validation()
    {
        var key = ApiKeyCipher.GenerateMasterKey();
        var cipher = ApiKeyCipher.Encrypt("sk-abc123", key);
        var bytes = Convert.FromBase64String(cipher);
        bytes[^1] ^= 0xFF; // 篡改 tag

        Should.Throw<CryptographicException>(() => ApiKeyCipher.Decrypt(Convert.ToBase64String(bytes), key));
    }

    [Fact]
    public void Wrong_master_key_fails()
    {
        var key1 = ApiKeyCipher.GenerateMasterKey();
        var key2 = ApiKeyCipher.GenerateMasterKey();
        var cipher = ApiKeyCipher.Encrypt("sk-abc123", key1);

        Should.Throw<CryptographicException>(() => ApiKeyCipher.Decrypt(cipher, key2)); // 主密钥丢失后旧密文不可解
    }

    [Fact]
    public void Nonce_is_random_each_time()
    {
        var key = ApiKeyCipher.GenerateMasterKey();
        var c1 = ApiKeyCipher.Encrypt("same", key);
        var c2 = ApiKeyCipher.Encrypt("same", key);

        c1.ShouldNotBe(c2); // nonce 每次随机
        ApiKeyCipher.Decrypt(c1, key).ShouldBe(ApiKeyCipher.Decrypt(c2, key));
    }
}
