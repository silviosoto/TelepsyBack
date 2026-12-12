using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using TelePsy.BLL.Services;

namespace TelePsy.Tests.Services;

public class EncryptionServiceTests
{
    private const string TestKey = "12345678901234567890123456789012"; // 32 bytes AES-256

    private static EncryptionService CreateService()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Encryption:Key"] = TestKey
            })
            .Build();

        return new EncryptionService(config);
    }

    [Fact]
    public void Encrypt_SamePlainTextTwice_ProducesDifferentCipherTextsWithRandomIv()
    {
        var service = CreateService();
        const string clinicalNote = "Diagnóstico confidencial del paciente";

        var firstCipher = service.Encrypt(clinicalNote);
        var secondCipher = service.Encrypt(clinicalNote);

        firstCipher.Should().StartWith("v2:");
        secondCipher.Should().StartWith("v2:");
        firstCipher.Should().NotBe(secondCipher);
        service.Decrypt(firstCipher).Should().Be(clinicalNote);
        service.Decrypt(secondCipher).Should().Be(clinicalNote);
    }

    [Fact]
    public void Decrypt_LegacyZeroIvCipherText_RemainsBackwardCompatible()
    {
        var service = CreateService();
        const string legacyPlainText = "Historia clínica heredada";
        var legacyCipher = EncryptLegacyZeroIv(legacyPlainText, TestKey);

        var decrypted = service.Decrypt(legacyCipher);

        decrypted.Should().Be(legacyPlainText);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void EncryptAndDecrypt_NullOrEmpty_ReturnsOriginal(string? input)
    {
        var service = CreateService();

        service.Encrypt(input!).Should().Be(input);
        service.Decrypt(input!).Should().Be(input);
    }

    private static string EncryptLegacyZeroIv(string plainText, string key)
    {
        using var aes = Aes.Create();
        aes.Key = Encoding.UTF8.GetBytes(key);
        aes.IV = new byte[16];
        using var ms = new MemoryStream();
        using (var cs = new CryptoStream(ms, aes.CreateEncryptor(), CryptoStreamMode.Write))
        using (var sw = new StreamWriter(cs))
        {
            sw.Write(plainText);
        }

        return Convert.ToBase64String(ms.ToArray());
    }
}
