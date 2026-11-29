using CashierPos.Application.Abstractions;
using Microsoft.AspNetCore.Identity;

namespace CashierPos.Infrastructure.Security;

/// <summary>PBKDF2 hashing from ASP.NET Core Identity, used for passwords and manager PINs.</summary>
public sealed class PasswordHashing : IPasswordHashing
{
    private static readonly PasswordHasher<object> Hasher = new();
    private static readonly object Subject = new();

    public string Hash(string value) => Hasher.HashPassword(Subject, value);

    public bool Verify(string hash, string value) =>
        Hasher.VerifyHashedPassword(Subject, hash, value) != PasswordVerificationResult.Failed;
}
