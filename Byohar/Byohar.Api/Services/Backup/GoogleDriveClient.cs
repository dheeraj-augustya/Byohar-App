using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Byohar.Api.Services.Backup;

/// <summary>Google said the saved permission is no good (revoked, expired or for another app).</summary>
public class DriveAccessRevokedException(string message) : Exception(message);

public record GoogleTokens(string AccessToken, string? RefreshToken, string Email);

public record DriveFile(string Id, string Name, string? WebViewLink);

/// <summary>
/// The few Google calls a backup needs, over plain HTTPS: sign-in (OAuth 2.0 authorization code),
/// refreshing and revoking the permission, folders and uploads in Drive.
/// Settings: Google:ClientId and Google:ClientSecret (an OAuth "Web application" client),
/// Google:RedirectUri (optional). The scope is drive.file: Shagun only sees files it created.
/// </summary>
public class GoogleDriveClient
{
    public const string Scope = "openid email https://www.googleapis.com/auth/drive.file";
    private const string FolderMime = "application/vnd.google-apps.folder";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly IConfiguration _config;

    public GoogleDriveClient(HttpClient http, IConfiguration config)
    {
        _http = http;
        _config = config;
    }

    private string ClientId => _config["Google:ClientId"]?.Trim() ?? "";
    private string ClientSecret => _config["Google:ClientSecret"]?.Trim() ?? "";

    /// <summary>True once the server has an OAuth client to sign owners in with.</summary>
    public bool IsConfigured => ClientId.Length > 0 && ClientSecret.Length > 0;

    public string AuthorizeUrl(string redirectUri, string state) =>
        "https://accounts.google.com/o/oauth2/v2/auth?" + Query(new()
        {
            ["client_id"] = ClientId,
            ["redirect_uri"] = redirectUri,
            ["response_type"] = "code",
            ["scope"] = Scope,
            // offline + consent: Google returns a refresh token, so nightly backups work without the owner.
            ["access_type"] = "offline",
            ["prompt"] = "consent",
            ["include_granted_scopes"] = "true",
            ["state"] = state,
        });

    public async Task<GoogleTokens> ExchangeCodeAsync(string code, string redirectUri, CancellationToken ct)
    {
        var token = await TokenAsync(new()
        {
            ["code"] = code,
            ["client_id"] = ClientId,
            ["client_secret"] = ClientSecret,
            ["redirect_uri"] = redirectUri,
            ["grant_type"] = "authorization_code",
        }, ct);
        if (string.IsNullOrEmpty(token.RefreshToken))
            throw new InvalidOperationException("Google didn't return a refresh token.");
        if (token.Scope?.Contains("drive.file") != true)
            throw new DriveAccessRevokedException("Drive permission was not granted.");

        using var request = new HttpRequestMessage(HttpMethod.Get, "https://openidconnect.googleapis.com/v1/userinfo");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        using var response = await _http.SendAsync(request, ct);
        var email = response.IsSuccessStatusCode
            ? (await response.Content.ReadFromJsonAsync<UserInfo>(Json, ct))?.Email
            : null;
        return new GoogleTokens(token.AccessToken, token.RefreshToken, email ?? "");
    }

    public async Task<string> AccessTokenAsync(string refreshToken, CancellationToken ct) =>
        (await TokenAsync(new()
        {
            ["refresh_token"] = refreshToken,
            ["client_id"] = ClientId,
            ["client_secret"] = ClientSecret,
            ["grant_type"] = "refresh_token",
        }, ct)).AccessToken;

    /// <summary>Withdraws the permission at Google. Best effort: the owner may have removed it already.</summary>
    public async Task RevokeAsync(string refreshToken, CancellationToken ct)
    {
        try
        {
            using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = refreshToken });
            using var _ = await _http.PostAsync("https://oauth2.googleapis.com/revoke", content, ct);
        }
        catch (HttpRequestException)
        {
            // Nothing more to do: the saved token is deleted anyway.
        }
    }

    /// <summary>The folder if it still exists (and isn't in the bin), else a new one.</summary>
    public async Task<string> EnsureFolderAsync(string accessToken, string? folderId, string name, string? parentId,
        CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(folderId))
        {
            using var check = Request(HttpMethod.Get,
                $"https://www.googleapis.com/drive/v3/files/{Uri.EscapeDataString(folderId)}?fields=id,trashed", accessToken);
            using var found = await _http.SendAsync(check, ct);
            if (found.IsSuccessStatusCode && (await found.Content.ReadFromJsonAsync<FileInfo>(Json, ct))?.Trashed == false)
                return folderId;
            if (found.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.Forbidden)) await Ensure(found, ct);
        }

        using var create = Request(HttpMethod.Post, "https://www.googleapis.com/drive/v3/files?fields=id", accessToken);
        create.Content = JsonContent.Create(new
        {
            name,
            mimeType = FolderMime,
            parents = parentId == null ? null : new[] { parentId },
        }, options: Json);
        using var created = await _http.SendAsync(create, ct);
        await Ensure(created, ct);
        return (await created.Content.ReadFromJsonAsync<FileInfo>(Json, ct))!.Id;
    }

    /// <summary>Uploads one file (up to 5 MB, Drive's limit for a single-request upload).</summary>
    public async Task<DriveFile> UploadAsync(string accessToken, string folderId, string name, string contentType,
        Stream content, CancellationToken ct)
    {
        var metadata = JsonSerializer.Serialize(new { name, parents = new[] { folderId } }, Json);
        using var body = new MultipartContent("related");
        body.Add(new StringContent(metadata, Encoding.UTF8, "application/json"));
        var file = new StreamContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        body.Add(file);

        using var request = Request(HttpMethod.Post,
            "https://www.googleapis.com/upload/drive/v3/files?uploadType=multipart&fields=id,name,webViewLink", accessToken);
        request.Content = body;
        using var response = await _http.SendAsync(request, ct);
        await Ensure(response, ct);
        var info = (await response.Content.ReadFromJsonAsync<FileInfo>(Json, ct))!;
        return new DriveFile(info.Id, info.Name ?? name, info.WebViewLink);
    }

    /// <summary>Files (not folders) directly in a folder, newest first.</summary>
    public async Task<List<DriveFile>> ListFilesAsync(string accessToken, string folderId, CancellationToken ct)
    {
        var q = $"'{folderId.Replace("'", "")}' in parents and trashed = false and mimeType != '{FolderMime}'";
        using var request = Request(HttpMethod.Get,
            "https://www.googleapis.com/drive/v3/files?" + Query(new()
            {
                ["q"] = q,
                ["orderBy"] = "createdTime desc",
                ["pageSize"] = "100",
                ["fields"] = "files(id,name,webViewLink)",
            }), accessToken);
        using var response = await _http.SendAsync(request, ct);
        await Ensure(response, ct);
        var list = await response.Content.ReadFromJsonAsync<FileList>(Json, ct);
        return list?.Files?.Select(f => new DriveFile(f.Id, f.Name ?? "", f.WebViewLink)).ToList() ?? [];
    }

    public async Task DeleteAsync(string accessToken, string fileId, CancellationToken ct)
    {
        using var request = Request(HttpMethod.Delete,
            $"https://www.googleapis.com/drive/v3/files/{Uri.EscapeDataString(fileId)}", accessToken);
        using var response = await _http.SendAsync(request, ct);
        if (response.StatusCode != HttpStatusCode.NotFound) await Ensure(response, ct);
    }

    // ───────────── Plumbing ─────────────

    private async Task<TokenResponse> TokenAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        using var content = new FormUrlEncodedContent(form);
        using var response = await _http.PostAsync("https://oauth2.googleapis.com/token", content, ct);
        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync(ct);
            // invalid_grant: the owner removed Shagun's access, or the token expired.
            if (error.Contains("invalid_grant")) throw new DriveAccessRevokedException("Google access was removed.");
            throw new HttpRequestException($"Google sign-in failed ({(int)response.StatusCode}).");
        }
        return (await response.Content.ReadFromJsonAsync<TokenResponse>(Json, ct))!;
    }

    private static HttpRequestMessage Request(HttpMethod method, string url, string accessToken)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return request;
    }

    private static async Task Ensure(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new DriveAccessRevokedException("Google access was removed.");
        var body = await response.Content.ReadAsStringAsync(ct);
        var reason = body.Contains("storageQuotaExceeded") ? "Google Drive is full."
            : body.Contains("rateLimitExceeded") || body.Contains("userRateLimitExceeded") ? "Google Drive is busy."
            : $"Google Drive error {(int)response.StatusCode}.";
        throw new HttpRequestException(reason);
    }

    private static string Query(Dictionary<string, string> values) =>
        string.Join("&", values.Select(kv => $"{kv.Key}={Uri.EscapeDataString(kv.Value)}"));

    private sealed class TokenResponse
    {
        [JsonPropertyName("access_token")] public string AccessToken { get; set; } = "";
        [JsonPropertyName("refresh_token")] public string? RefreshToken { get; set; }
        [JsonPropertyName("scope")] public string? Scope { get; set; }
    }

    private sealed class UserInfo
    {
        public string? Email { get; set; }
    }

    private sealed class FileInfo
    {
        public string Id { get; set; } = "";
        public string? Name { get; set; }
        public string? WebViewLink { get; set; }
        public bool Trashed { get; set; }
    }

    private sealed class FileList
    {
        public List<FileInfo>? Files { get; set; }
    }
}
