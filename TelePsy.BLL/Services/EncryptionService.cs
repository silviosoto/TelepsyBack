using Microsoft.Extensions.Configuration;
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using TelePsy.BLL.Interfaces;

namespace TelePsy.BLL.Services
{
    public class EncryptionService : IEncryptionService
    {
        private const string Version2Prefix = "v2:";
        private const int IvSizeBytes = 16;

        private readonly string _key;

        public EncryptionService(IConfiguration configuration)
        {
            _key = configuration["Encryption:Key"] ?? string.Empty; // Should be 32 chars for AES-256
        }

        public string Encrypt(string plainText)
        {
            if (string.IsNullOrEmpty(plainText)) return plainText;
            EnsureKeyConfigured();

            byte[] iv = RandomNumberGenerator.GetBytes(IvSizeBytes);
            byte[] cipherBytes;

            using (Aes aes = Aes.Create())
            {
                aes.Key = Encoding.UTF8.GetBytes(_key);
                aes.IV = iv;

                ICryptoTransform encryptor = aes.CreateEncryptor(aes.Key, aes.IV);

                using (MemoryStream memoryStream = new MemoryStream())
                {
                    using (CryptoStream cryptoStream =
                           new CryptoStream(memoryStream, encryptor, CryptoStreamMode.Write))
                    {
                        using (StreamWriter streamWriter = new StreamWriter(cryptoStream))
                        {
                            streamWriter.Write(plainText);
                        }

                        cipherBytes = memoryStream.ToArray();
                    }
                }
            }

            byte[] combined = new byte[iv.Length + cipherBytes.Length];
            Buffer.BlockCopy(iv, 0, combined, 0, iv.Length);
            Buffer.BlockCopy(cipherBytes, 0, combined, iv.Length, cipherBytes.Length);

            return Version2Prefix + Convert.ToBase64String(combined);
        }

        public string Decrypt(string cipherText)
        {
            if (string.IsNullOrEmpty(cipherText)) return cipherText;
            EnsureKeyConfigured();

            byte[] iv;
            byte[] encryptedBytes;

            if (cipherText.StartsWith(Version2Prefix, StringComparison.Ordinal))
            {
                byte[] combined = Convert.FromBase64String(cipherText[Version2Prefix.Length..]);
                if (combined.Length <= IvSizeBytes)
                {
                    throw new CryptographicException("Invalid v2 encrypted payload.");
                }

                iv = new byte[IvSizeBytes];
                encryptedBytes = new byte[combined.Length - IvSizeBytes];
                Buffer.BlockCopy(combined, 0, iv, 0, IvSizeBytes);
                Buffer.BlockCopy(combined, IvSizeBytes, encryptedBytes, 0, encryptedBytes.Length);
            }
            else
            {
                // Backward compatibility for legacy records encrypted with static zero IV
                iv = new byte[IvSizeBytes];
                encryptedBytes = Convert.FromBase64String(cipherText);
            }

            using (Aes aes = Aes.Create())
            {
                aes.Key = Encoding.UTF8.GetBytes(_key);
                aes.IV = iv;
                ICryptoTransform decryptor = aes.CreateDecryptor(aes.Key, aes.IV);

                using (MemoryStream memoryStream = new MemoryStream(encryptedBytes))
                {
                    using (CryptoStream cryptoStream =
                           new CryptoStream(memoryStream, decryptor, CryptoStreamMode.Read))
                    {
                        using (StreamReader streamReader = new StreamReader(cryptoStream))
                        {
                            return streamReader.ReadToEnd();
                        }
                    }
                }
            }
        }

        private void EnsureKeyConfigured()
        {
            if (string.IsNullOrWhiteSpace(_key))
            {
                throw new InvalidOperationException("Encryption:Key is not configured.");
            }
        }
    }
}
