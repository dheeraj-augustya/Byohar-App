using System.Text;
using System.Text.RegularExpressions;

namespace Byohar.Application.Features.Invitations.Themes;

/// <param name="Fixed">Always shown (it can still be moved).</param>
/// <param name="Group">Sections of one group stand together and can change places with each other.</param>
public record DesignSection(string Key, string Name, bool Fixed, int Group);

/// <summary>
/// The parts of a design the Theme tab can hide or move. In the HTML each stands between
/// <c>&lt;!--section:gifts|Gifts--&gt;</c> (add <c>|fixed</c> to keep it always shown) and <c>&lt;!--/section--&gt;</c>.
/// One can hold others. <c>&lt;!--number--&gt;</c> inside one is its number: I, II, III or 1, 2, 3 in Hindi.
/// </summary>
public static partial class DesignSections
{
    [GeneratedRegex(@"<!--section:(?<key>[a-z][a-z0-9-]*)\|(?<name>[^|>]+)(?<fixed>\|fixed)?-->|(?<end><!--/section-->)")]
    private static partial Regex Mark();

    private const string NumberMark = "<!--number-->";
    private static readonly string[] Roman = ["I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X"];

    private sealed class Part
    {
        public string? Text;
        public DesignSection? Section;
        public readonly List<Part> Inside = [];
    }

    private static Part Parse(string html, out int groups)
    {
        var root = new Part();
        var open = new Stack<Part>([root]);
        var at = 0;
        groups = 0;
        foreach (Match m in Mark().Matches(html))
        {
            open.Peek().Inside.Add(new Part { Text = html[at..m.Index] });
            at = m.Index + m.Length;
            if (m.Groups["end"].Success)
            {
                if (open.Count > 1) open.Pop();
                continue;
            }
            // Only spaces since the last section: the same group.
            var beside = open.Peek().Inside;
            var last = beside.FindLastIndex(p => p.Section != null);
            var together = last >= 0 && beside.Skip(last + 1).All(p => string.IsNullOrWhiteSpace(p.Text));
            var part = new Part
            {
                Section = new DesignSection(m.Groups["key"].Value, m.Groups["name"].Value.Trim(), m.Groups["fixed"].Success,
                    together ? beside[last].Section!.Group : ++groups),
            };
            beside.Add(part);
            open.Push(part);
        }
        open.Peek().Inside.Add(new Part { Text = html[at..] });
        return root;
    }

    public static List<DesignSection> Of(string html)
    {
        static IEnumerable<DesignSection> All(Part part) => part.Inside.Where(p => p.Section != null).SelectMany(p => All(p).Prepend(p.Section!));
        return All(Parse(html, out _)).ToList();
    }

    /// <summary>The HTML with the theme's sections, without the marks.</summary>
    public static string Apply(string html, DesignLook? look, bool hindi)
    {
        if (!html.Contains("<!--section:", StringComparison.Ordinal)) return html;
        var (order, output, number) = (look?.Order ?? [], new StringBuilder(html.Length), 0);

        void Write(Part part)
        {
            // For each place, the section that stands there. Ones the theme doesn't name stay where they are.
            var parts = part.Inside.ToArray();
            foreach (var group in Enumerable.Range(0, parts.Length).Where(i => parts[i].Section is { } s && order.Contains(s.Key)).GroupBy(i => parts[i].Section!.Group).ToList())
            {
                var moved = group.OrderBy(i => order.IndexOf(parts[i].Section!.Key)).Select(i => parts[i]).ToList();
                foreach (var (place, one) in group.Zip(moved).ToList()) parts[place] = one;
            }
            foreach (var one in parts)
            {
                if (one.Text != null) output.Append(one.Text);
                else if (one.Section!.Fixed || look?.Hidden?.Contains(one.Section.Key) != true) WriteNumbered(one);
            }
        }

        void WriteNumbered(Part part)
        {
            var start = output.Length;
            Write(part);
            var text = output.ToString(start, output.Length - start);
            if (!text.Contains(NumberMark)) return;
            number++;
            output.Length = start;
            output.Append(text.Replace(NumberMark, hindi || number > Roman.Length ? number.ToString() : Roman[number - 1]));
        }

        Write(Parse(html, out _));
        return output.ToString();
    }
}
