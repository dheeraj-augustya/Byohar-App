using Google.Apis.Auth;

namespace Byohar.Api.Services.Account;

/// <summary>Who Google says is signing in. <see cref="Id"/> never changes; the email can.</summary>
public record GoogleUser(string Id, string Email, string FirstName, string LastName);

/// <summary>Google's key service couldn't be reached, so nothing is known about the token.</summary>
public class GoogleUnavailableException(Exception inner) : Exception("Google could not be reached.", inner);

public interface IGoogleIdentity
{
    /// <summary>The server has a Google client id (Google:ClientId).</summary>
    bool IsConfigured { get; }

    /// <summary>Null when the token is not a valid Google sign-in for this app.</summary>
    Task<GoogleUser?> VerifyAsync(string? idToken, CancellationToken ct);
}

/// <summary>
/// Checks a Google ID token with Google's own library: signature, expiry, issuer, and that it was
/// made for our Web client id. A token made for any other app is refused.
/// </summary>
public class GoogleIdentity : IGoogleIdentity
{
    private static readonly string[] Issuers = ["https://accounts.google.com", "accounts.google.com"];

    private readonly string _clientId;
    private readonly string _keysUrl;
    private readonly ILogger<GoogleIdentity> _log;

    public GoogleIdentity(IConfiguration config, ILogger<GoogleIdentity> log)
        : this(config["Google:ClientId"], "https://www.googleapis.com/oauth2/v3/certs", log) { }

    /// <summary>The address of the keys is not a setting: only tests pass another one.</summary>
    public GoogleIdentity(string? clientId, string keysUrl, ILogger<GoogleIdentity> log)
    {
        _clientId = clientId?.Trim() ?? "";
        _keysUrl = keysUrl;
        _log = log;
    }

    public bool IsConfigured => _clientId.Length > 0;

    public async Task<GoogleUser?> VerifyAsync(string? idToken, CancellationToken ct)
    {
        // Without a client id the library would accept a token made for any app.
        if (!IsConfigured || string.IsNullOrWhiteSpace(idToken) || idToken.Length > 8192) return null;

        GoogleJsonWebSignature.Payload google;
        try
        {
            var options = new SignedTokenVerificationOptions { CertificatesUrl = _keysUrl };
            options.TrustedAudiences.Add(_clientId);
            foreach (var issuer in Issuers) options.TrustedIssuers.Add(issuer);
            google = await JsonWebSignature.VerifySignedTokenAsync<GoogleJsonWebSignature.Payload>(idToken, options, ct);
        }
        catch (InvalidJwtException e)
        {
            _log.LogInformation("Google token refused: {Reason}", e.Message);
            return null;
        }
        catch (Exception e) when (e is HttpRequestException or TimeoutException
            || e is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new GoogleUnavailableException(e);
        }
        catch (Exception e) when (e is FormatException or ArgumentException or Newtonsoft.Json.JsonException)
        {
            return null; // not a token at all
        }

        if (string.IsNullOrEmpty(google.Subject) || string.IsNullOrWhiteSpace(google.Email) || !google.EmailVerified)
            return null;
        var first = google.GivenName ?? google.Name ?? google.Email.Split('@')[0];
        return new GoogleUser(google.Subject, google.Email.Trim(), first, google.FamilyName ?? "");
    }
}
