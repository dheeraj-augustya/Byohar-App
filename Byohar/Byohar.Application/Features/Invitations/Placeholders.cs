using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Byohar.Application.Features.Invitations;

/// <summary>
/// The {{placeholder}} language of invitation designs (a small, logic-less Mustache subset):
/// <list type="bullet">
///   <item><c>{{guest.name}}</c> inserts a value (HTML-escaped in cards).</item>
///   <item><c>{{#events}}…{{/events}}</c> repeats for each item of a list, or shows once if the value is set.</item>
///   <item><c>{{^ceremony.location}}…{{/ceremony.location}}</c> shows only when the value is empty.</item>
///   <item><c>{{.}}</c> is the current item inside a section.</item>
/// </list>
/// <list type="bullet"><item><c>{{{symbol}}}</c> inserts one of our own drawings as it is.</item></list>
/// Values come from a JSON model, so the same model also feeds the design's script.
/// Three brackets never read the model, only the drawings passed in by our code: typed names can never inject markup.
/// </summary>
public static partial class Placeholders
{
    [GeneratedRegex(@"\{\{\{\s*(?<drawing>[A-Za-z_][\w.]*)\s*\}\}\}|\{\{\s*([#^/]?)\s*(\.|[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)*)\s*\}\}")]
    private static partial Regex Tag();

    private abstract record Node;
    private sealed record TextNode(string Text) : Node;
    private sealed record ValueNode(string Path) : Node;
    private sealed record DrawingNode(string Name) : Node;
    private sealed record SectionNode(string Path, bool Inverted, List<Node> Children) : Node;

    /// <summary>
    /// Syntax errors (unclosed or mismatched sections) and, when a sample model is given,
    /// placeholders that don't exist in it. Empty = valid.
    /// </summary>
    /// <param name="drawings">The drawings this template may use; null = none.</param>
    public static List<string> Validate(string template, JsonElement? sample = null, IEnumerable<string>? drawings = null)
    {
        var errors = new List<string>();
        var nodes = Parse(template, errors);
        var known = drawings?.ToList() ?? [];
        errors.AddRange(Tag().Matches(template).Select(m => m.Groups["drawing"].Value).Where(n => n.Length > 0 && !known.Contains(n)).Distinct()
            .Select(n => known.Count == 0
                ? $"{{{{{{{n}}}}}}}: three brackets work only in the HTML of a card. Use two."
                : $"{{{{{{{n}}}}}}}: three brackets are only for our drawings ({string.Join(", ", known)}). Use two."));
        if (errors.Count == 0 && sample is { } model)
        {
            var unknown = new SortedSet<string>(StringComparer.Ordinal);
            RenderNodes(nodes, new Stack<JsonElement>(new[] { model }), new StringBuilder(), false, unknown, null);
            errors.AddRange(unknown.Select(p => $"Unknown placeholder {{{{{p}}}}}."));
        }
        return errors;
    }

    /// <summary>Fills the template. Broken syntax renders as plain text rather than failing.</summary>
    /// <param name="drawings">Markup made or cleaned by our own code, by name. Never anything typed by a user.</param>
    public static string Render(string template, JsonElement model, bool htmlEncode, IReadOnlyDictionary<string, string>? drawings = null)
    {
        var errors = new List<string>();
        var nodes = Parse(template, errors);
        if (errors.Count > 0) return htmlEncode ? WebUtility.HtmlEncode(template) : template;

        var output = new StringBuilder(template.Length + 256);
        RenderNodes(nodes, new Stack<JsonElement>(new[] { model }), output, htmlEncode, null, drawings);
        return output.ToString();
    }

    // ─────────────────────────────── Parsing ───────────────────────────────

    private static List<Node> Parse(string template, List<string> errors)
    {
        if (Tag().Replace(template, "").Contains("{{", StringComparison.Ordinal))
            errors.Add("Malformed placeholder. Check its name and closing braces.");
        var root = new List<Node>();
        var open = new Stack<SectionNode>();
        var current = root;
        var position = 0;

        foreach (Match tag in Tag().Matches(template))
        {
            if (tag.Index > position) current.Add(new TextNode(template[position..tag.Index]));
            position = tag.Index + tag.Length;

            if (tag.Groups["drawing"] is { Success: true } drawing)
            {
                current.Add(new DrawingNode(drawing.Value));
                continue;
            }

            var kind = tag.Groups[1].Value;
            var path = tag.Groups[2].Value;
            switch (kind)
            {
                case "#" or "^":
                    var section = new SectionNode(path, kind == "^", new List<Node>());
                    current.Add(section);
                    open.Push(section);
                    current = section.Children;
                    break;
                case "/":
                    if (open.Count == 0 || open.Peek().Path != path)
                    {
                        errors.Add(open.Count == 0
                            ? $"{{{{/{path}}}}} closes a section that was never opened."
                            : $"{{{{/{path}}}}} closes {{{{#{open.Peek().Path}}}}}; close that one first.");
                        return root;
                    }
                    open.Pop();
                    current = open.Count == 0 ? root : open.Peek().Children;
                    break;
                default:
                    current.Add(new ValueNode(path));
                    break;
            }
        }

        if (position < template.Length) current.Add(new TextNode(template[position..]));
        if (open.Count > 0) errors.Add($"{{{{#{open.Peek().Path}}}}} is never closed with {{{{/{open.Peek().Path}}}}}.");
        return root;
    }

    // ─────────────────────────────── Rendering ───────────────────────────────

    private static void RenderNodes(List<Node> nodes, Stack<JsonElement> scope, StringBuilder output,
        bool htmlEncode, ISet<string>? unknown, IReadOnlyDictionary<string, string>? drawings)
    {
        foreach (var node in nodes)
        {
            switch (node)
            {
                case TextNode text:
                    output.Append(text.Text);
                    break;

                case DrawingNode drawing:
                    if (drawings != null && drawings.TryGetValue(drawing.Name, out var markup)) output.Append(markup);
                    break;

                case ValueNode value:
                    var found = Lookup(scope, value.Path);
                    if (found is null) unknown?.Add(value.Path);
                    var str = found is { } v ? AsText(v) : string.Empty;
                    output.Append(htmlEncode ? WebUtility.HtmlEncode(str) : str);
                    break;

                case SectionNode section:
                    var target = Lookup(scope, section.Path);
                    if (target is null) unknown?.Add(section.Path);
                    var truthy = target is { } t && IsTruthy(t);

                    if (unknown != null && (section.Inverted || !truthy))
                        RenderNodes(section.Children, scope, output, htmlEncode, unknown, drawings);
                    else if (section.Inverted)
                    {
                        if (!truthy) RenderNodes(section.Children, scope, output, htmlEncode, unknown, drawings);
                    }
                    else if (truthy && target!.Value.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in target.Value.EnumerateArray())
                        {
                            scope.Push(item);
                            RenderNodes(section.Children, scope, output, htmlEncode, unknown, drawings);
                            scope.Pop();
                        }
                    }
                    else if (truthy)
                    {
                        scope.Push(target!.Value);
                        RenderNodes(section.Children, scope, output, htmlEncode, unknown, drawings);
                        scope.Pop();
                    }
                    break;
            }
        }
    }

    /// <summary>
    /// Finds the first name in the innermost scope that has it, then walks the rest of the path.
    /// Null when the path doesn't exist (an existing null value is returned as a JSON null).
    /// </summary>
    private static JsonElement? Lookup(Stack<JsonElement> scope, string path)
    {
        if (path == ".") return scope.Peek();

        var parts = path.Split('.');
        foreach (var context in scope) // Stack enumerates innermost first
        {
            if (context.ValueKind != JsonValueKind.Object || !context.TryGetProperty(parts[0], out var value))
                continue;
            for (var i = 1; i < parts.Length; i++)
            {
                if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(parts[i], out value))
                    return null;
            }
            return value;
        }
        return null;
    }

    private static bool IsTruthy(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined or JsonValueKind.False => false,
        JsonValueKind.String => value.GetString()!.Length > 0,
        JsonValueKind.Array => value.GetArrayLength() > 0,
        _ => true,
    };

    private static string AsText(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!,
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => string.Empty,
    };
}
