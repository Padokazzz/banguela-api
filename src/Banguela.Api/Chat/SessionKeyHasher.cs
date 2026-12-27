using System.Security.Cryptography;
using System.Text;

namespace Banguela.Api.Chat;

public static class SessionKeyHasher
{
    public static string Hash(string sessionId) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sessionId)));
}
