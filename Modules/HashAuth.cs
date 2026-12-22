using System.Security.Cryptography;
using System.Text;

namespace TownOfHostL
{
    public class HashAuth
    {
        public readonly string HashValue;

        private readonly string salt;
        private HashAlgorithm algorithm;
        public HashAuth(string hashValue, string salt = null, HashAlgorithm algorithm = null)
        {
            HashValue = hashValue;
            this.salt = salt;
            this.algorithm = algorithm ?? SHA256.Create(); // 引数のalgorithmがnullの場合のみ新しく作る
        }

        public bool CheckString(string value)
        {
            var hash = CalculateHash(value);
            return HashValue == hash;
        }
        public string CalculateHash(string source)
            => HashAuth.CalculateHash(source, salt, algorithm);

        public static string CalculateHash(string source, string salt = null, HashAlgorithm algorithm = null)
        {
            algorithm ??= SHA256.Create();

            if (salt != null) source += salt;

            var sourceBytes = Encoding.UTF8.GetBytes(source);

            var hashBytes = algorithm.ComputeHash(sourceBytes);

            var sb = new StringBuilder();
            foreach (var b in hashBytes)
                sb.Append(b.ToString("x2")); //1byteずつ2桁の16進法表記に変換する

            return sb.ToString();
        }

    }
}