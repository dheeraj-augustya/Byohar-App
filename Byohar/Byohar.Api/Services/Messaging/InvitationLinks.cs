using Byohar.Application.Interfaces.Messaging;

namespace Byohar.Api.Services.Messaging;

/// <summary>
/// Builds the public links put in invitations, from the "Invitations" settings:
/// <list type="bullet">
///   <item><c>PublicBaseUrl</c>: this API's public address (invitation pages are served here).
///   When empty, the address of the current request is used, so a phone test build that calls the
///   API by the PC's Wi-Fi address gets links that work on the phone.</item>
///   <item><c>GuestWebUrl</c>: the guest web app (digital card, check-in, gallery).</item>
/// </list>
/// Set both on a real server: background jobs have no request to take an address from.
/// </summary>
public class InvitationLinks : IInvitationLinks
{
    private const string LocalApi = "http://localhost:5012";
    private const string LocalGuestWeb = "http://localhost:8085";

    private readonly IConfiguration _config;
    private readonly IHttpContextAccessor _http;

    public InvitationLinks(IConfiguration config, IHttpContextAccessor http)
    {
        _config = config;
        _http = http;
    }

    public string Invitation(string cardCode) => $"{ApiBase}/i/{cardCode}";

    public string Card(string cardCode) => $"{GuestWebBase}/#/c/{cardCode}";

    public string Sample(Guid templateId, string inviteCode = null) =>
        $"{ApiBase}/i/sample/{templateId}" + (string.IsNullOrEmpty(inviteCode) ? "" : $"?w={Uri.EscapeDataString(inviteCode)}");

    public string PrintFonts => $"{ApiBase}/print-fonts";

    public string ShareImage(string url)
    {
        return string.IsNullOrWhiteSpace(url) || !url.StartsWith('/') ? url : Full(url);
    }

    public string Full(string path)
    {
        var full = ApiBase + path;
        // Behind a proxy the request can look like http; WhatsApp needs https. Local test addresses stay http.
        return Uri.TryCreate(full, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttp
               && uri.HostNameType == UriHostNameType.Dns && !uri.IsLoopback && uri.IsDefaultPort
            ? "https" + full[4..]
            : full;
    }

    private string ApiBase => Trimmed(_config["Invitations:PublicBaseUrl"]) ?? RequestOrigin() ?? LocalApi;

    private string GuestWebBase => Trimmed(_config["Invitations:GuestWebUrl"]) ?? LocalGuestWeb;

    private string RequestOrigin()
    {
        var request = _http.HttpContext?.Request;
        return request is { Host.HasValue: true } ? $"{request.Scheme}://{request.Host}" : null;
    }

    private static string Trimmed(string url) => string.IsNullOrWhiteSpace(url) ? null : url.Trim().TrimEnd('/');
}
