using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Byohar.Application.Features.Invitations;

/// <summary>
/// Chooses what goes into <c>window.INVITATION</c>. The invitation page is public, so it carries only
/// the fields whose names appear in the design's script, not everything known about the guest.
/// A script must therefore name each field it reads (<c>guest.name</c>); looping over all fields finds
/// only the named ones.
/// </summary>
public static partial class ScriptData
{
    [GeneratedRegex(@"[A-Za-z_]\w*")]
    private static partial Regex Word();

    public static JsonObject For(JsonElement model, string script) =>
        Pick(model, Word().Matches(script).Select(m => m.Value).ToHashSet(StringComparer.Ordinal));

    private static JsonObject Pick(JsonElement source, HashSet<string> named)
    {
        var picked = new JsonObject();
        foreach (var field in source.EnumerateObject().Where(f => named.Contains(f.Name)))
            picked[field.Name] = field.Value.ValueKind switch
            {
                JsonValueKind.Object => Pick(field.Value, named),
                JsonValueKind.Array => new JsonArray(field.Value.EnumerateArray().Select(i => (JsonNode)Pick(i, named)).ToArray()),
                _ => JsonNode.Parse(field.Value.GetRawText()),
            };
        return picked;
    }
}
