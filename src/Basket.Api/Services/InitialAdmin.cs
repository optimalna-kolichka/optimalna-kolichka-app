using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;

namespace Basket.Api.Services;

/// <summary>Първият администратор от Admin__InitialPassword (т. 6, Таблица 7).</summary>
public static class InitialAdmin
{
    public const string UserName = "admin";

    /// <summary>Claim на администратор с генерирана парола: до смяната ѝ административните адреси връщат 403.</summary>
    public const string MustChangePasswordClaim = "must_change_password";

    /// <summary>
    /// Създава администратора, ако в базата още няма такъв. При празна парола генерира случайна и я връща,
    /// за да се покаже еднократно в изхода; иначе връща null.
    /// </summary>
    public static async Task<string?> EnsureAsync(IServiceProvider services, string? configuredPassword)
    {
        var users = services.GetRequiredService<UserManager<IdentityUser>>();
        if ((await users.GetUsersInRoleAsync("Admin")).Count > 0)
            return null;

        // Обикновен потребител с това име не се повишава: някой може да го е регистрирал преди нас.
        if (await users.FindByNameAsync(UserName) is not null)
            throw new InvalidOperationException(
                $"Потребителят „{UserName}“ съществува, но не е администратор. Изтрийте го или му дайте ролята ръчно.");

        var generated = string.IsNullOrWhiteSpace(configuredPassword);
        // 24 случайни байта в Base64 плюс по един знак от всеки вид, нужен на правилата на Identity.
        var password = generated ? Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)) + "aA1!" : configuredPassword!;

        var admin = new IdentityUser { UserName = UserName };
        Check(await users.CreateAsync(admin, password), "създаването на администратора");
        try
        {
            Check(await users.AddToRoleAsync(admin, "Admin"), "ролята Admin");
            if (generated)
                Check(await users.AddClaimAsync(admin, new Claim(MustChangePasswordClaim, "true")), "изискването за смяна на паролата");
        }
        catch
        {
            // Без това следващото стартиране би го сметнало за чужд потребител „admin“.
            await users.DeleteAsync(admin);
            throw;
        }

        return generated ? password : null;
    }

    private static void Check(IdentityResult result, string step)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException(
                $"Първият администратор не е създаден ({step}): " + string.Join("; ", result.Errors.Select(e => e.Description)));
    }
}
