using System.Security.Cryptography;
using System.Text;

namespace Promise.Api.Helpers;

internal static class MerchantAuth
{
    public static Merchant? Authenticate(PromiseDb db, MerchantApiAuth? auth, IConfiguration configuration)
    {
        if (auth?.ApiKey?.Length != 64 || auth.ApiSecret?.Length != 64) return null;
        var merchant = db.Merchants.FirstOrDefault(m => m.ApiKey == auth.ApiKey && m.IsActive);
        if (merchant?.Salt is null || merchant.ApiSecretHash is null || !IsApproved(configuration, merchant.UserId)) return null;
        var hash = Security.GetPasswordHash(auth.ApiSecret, merchant.Salt);
        if (!HashesEqual(hash, merchant.ApiSecretHash)) return null;
        return merchant;
    }
    public static bool IsApproved(IConfiguration configuration, long userId) =>
        userId > 0 && configuration.GetSection("MerchantRegistration:AllowedUserIds").GetChildren()
            .Any(entry => long.TryParse(entry.Value, out var id) && id == userId);

    public static bool HashesEqual(string computed, string expected) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(computed), Encoding.UTF8.GetBytes(expected));

    public static string GenerateCredential() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
}
