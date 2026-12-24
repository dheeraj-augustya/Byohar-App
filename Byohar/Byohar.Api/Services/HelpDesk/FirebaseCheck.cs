using System.Net.Http.Headers;
using System.Text.Json;
using Google.Apis.Auth.OAuth2;

namespace Byohar.Api.Services.HelpDesk;

/// <summary>Asks Firebase whether this server may send messages. Nothing reaches any phone.</summary>
public class FirebaseCheck(HttpClient http, HelpDeskService desk, ILogger<FirebaseCheck> log)
{
    /// <returns>What is wrong, or null when messages can be sent.</returns>
    public async Task<string?> ProblemAsync(CancellationToken ct)
    {
        if (await desk.FirebaseAsync(ct) is not var (project, account)) return "Add the two Firebase files first.";
        try
        {
            var credential = CredentialFactory.FromJson<ServiceAccountCredential>(account).ToGoogleCredential()
                .CreateScoped("https://www.googleapis.com/auth/firebase.messaging");
            var token = await credential.UnderlyingCredential.GetAccessTokenForRequestAsync(cancellationToken: ct);
            using var request = new HttpRequestMessage(HttpMethod.Post, $"https://fcm.googleapis.com/v1/projects/{Uri.EscapeDataString(project)}/messages:send")
            {
                // "validate_only": Google checks everything and sends nothing.
                Content = JsonContent.Create(new { validate_only = true, message = new { topic = "connection-check", notification = new { title = "Check", body = "Check" } } }),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await http.SendAsync(request, ct);
            if (response.IsSuccessStatusCode) return null;
            var answer = await response.Content.ReadAsStringAsync(ct);
            log.LogWarning("Firebase answered {Status} to the check", (int)response.StatusCode);
            return "Firebase says: " + Message(answer);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            log.LogWarning(ex, "The Firebase check failed");
            return "Firebase didn't accept the service account. It may have been deleted: make a new private key and upload it again.";
        }
    }

    private static string Message(string answer)
    {
        try { return JsonDocument.Parse(answer).RootElement.GetProperty("error").GetProperty("message").GetString() ?? "unknown error"; }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { return "unknown error"; }
    }
}
