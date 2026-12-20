using System.Security.Cryptography;

namespace Byohar.Application.Features.Invites;

/// <summary>Random, unguessable codes for QR and card links (no look-alike characters).</summary>
public static class ShortCode
{
    private const string Alphabet = "abcdefghjkmnpqrstuvwxyz23456789";

    public static string New(int length = 10)
    {
        Span<char> chars = stackalloc char[length];
        for (var i = 0; i < length; i++)
            chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return new string(chars);
    }

    /// <summary>Codes are lower-case letters/digits only; anything else is rejected before a DB lookup.</summary>
    public static bool LooksValid(string? code) =>
        !string.IsNullOrWhiteSpace(code) && code.Length is >= 6 and <= 32 && code.All(c => Alphabet.Contains(c));
}
