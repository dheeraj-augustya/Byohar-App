namespace Byohar.Application.Features.Invitations;

/// <summary>Phone numbers in the international digits-only form WhatsApp expects.</summary>
public static class WhatsAppNumber
{
    /// <summary>
    /// "098765 43210" → "919876543210". Indian 10-digit numbers get the 91 country code.
    /// Null when the number can't be a WhatsApp number.
    /// </summary>
    public static string? Normalize(string? mobile)
    {
        var digits = new string((mobile ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
        if (mobile?.TrimStart().StartsWith('+') == true)
            return digits.Length is >= 8 and <= 15 && digits[0] != '0' ? digits : null;
        if (digits.Length == 11 && digits[0] == '0') digits = digits[1..];
        if (digits.Length == 10) digits = "91" + digits;
        return digits.Length is >= 11 and <= 15 ? digits : null;
    }

    /// <summary>Opens a chat with the text filled in; the owner taps Send. Null without a usable number.</summary>
    public static string? ChatLink(string? mobile, string text) =>
        Normalize(mobile) is { } to ? $"https://wa.me/{to}?text={Uri.EscapeDataString(text)}" : null;
}
