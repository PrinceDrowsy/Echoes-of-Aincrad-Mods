using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Cardinal;

/// <summary>Cardinal's built-in help: Markdown pages baked into the exe, drawn as a FlowDocument.</summary>
/// <remarks>Only the Markdown the pages use: headings, paragraphs, bullet and numbered lists one level deep, bold, italic, code, links,
/// <c>&gt;</c> quotes and <c>::: note</c> / <c>::: spoiler</c> blocks. A page can open with a <c>---</c> header naming its section
/// and its in-story date.</remarks>
public static partial class Wiki
{
    /// <param name="When">The in-story date as yyyy-mm-dd, so plain text sorting gets it right; empty for pages with none.</param>
    public sealed record Page(string Name, string Title, string Section, string When, string Text)
    {
        // What Find reads: each line as it shows on screen, and whether a folded spoiler hides it.
        internal List<(string Text, bool Spoiler)> Lines { get; } = Plain(Text);
    }

    /// <summary>A page Find turned up: the line that matched, and what to light up on the page.</summary>
    /// <remarks>A class, not a record: two hits on the same page must stay different items, or the list keeps the old one selected.</remarks>
    public sealed class Hit(Page page, string snippet, string[] marks)
    {
        public Page Page => page;
        public string Snippet => snippet;
        public string[] Marks => marks;
    }

    // The order they're listed in. Each one is Wiki/NAME.md.
    static readonly string[] Names = ["github", "npcs", "calendar", "hangers", "lore", "lore-time", "lore-cooking", "coming-soon"];

    public static IReadOnlyList<Page> Pages { get; } = [.. Names.Select(Read)];

    static Page Read(string name)
    {
        using var stream = typeof(Wiki).Assembly.GetManifestResourceStream($"Cardinal.Wiki.{name}.md")!;
        var text = new StreamReader(stream).ReadToEnd().Replace("\r", "");
        string section = "Guides", when = "";
        if (text.StartsWith("---\n"))
        {
            var end = text.IndexOf("\n---\n", 3);
            foreach (var line in text[4..end].Split('\n'))
            {
                var colon = line.IndexOf(':');
                var value = line[(colon + 1)..].Trim();
                switch (line[..colon])
                {
                    case "section": section = value; break;
                    case "when": when = value; break;
                }
            }
            text = text[(end + 5)..];
        }
        return new Page(name, text[..text.IndexOf('\n')].TrimStart('#', ' '), section, when, text);
    }

    [GeneratedRegex(@"^(#{1,3}) (.*)$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^( *)(-|\d+\.) (.*)$")]
    private static partial Regex Item();

    [GeneratedRegex(@"^> ?(.*)$")]
    private static partial Regex Quote();

    // "::: note Title" or "::: spoiler Title" opens a block, a bare ":::" closes it. They don't nest.
    [GeneratedRegex(@"^:::(?: (note|spoiler) ?(.*))?$")]
    private static partial Regex Fence();

    // Italic wants a letter right after its star, so a lone star in a kaomoji like (*´艸`) stays a star.
    [GeneratedRegex(@"\*\*(.+?)\*\*|`([^`]+)`|\[([^\]]+)\]\(([^)]+)\)|\*(\p{L}[^*]*)\*")]
    private static partial Regex Inline();

    [GeneratedRegex(@"^ *(#{1,3} |> ?|- |\d+\. )")]
    private static partial Regex Marker();

    static readonly CompareInfo Compare = CultureInfo.InvariantCulture.CompareInfo;

    // Loose on purpose: ハシバミ finds はしばみ, and a full-width ＡＧＩ finds AGI. Japanese quotes mix all of these.
    const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreKanaType | CompareOptions.IgnoreWidth;

    static readonly SolidColorBrush Highlight = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xE6, 0x80)));
    static readonly SolidColorBrush Tint = Freeze(new SolidColorBrush(Color.FromRgb(0xF3, 0xF1, 0xFA)));

    static SolidColorBrush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    static string[] Words(string query) => query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    static List<(string, bool)> Plain(string text)
    {
        var lines = new List<(string, bool)>();
        var spoiler = false;
        foreach (var line in text.Split('\n'))
        {
            if (Fence().Match(line) is { Success: true } fence)
            {
                spoiler = fence.Groups[1].Value == "spoiler";
                // A folded block's title still shows, so it's fair game for Find.
                if (fence.Groups[2].Length > 0)
                    lines.Add((fence.Groups[2].Value, false));
            }
            else if (line.Trim().Length > 0)
                lines.Add((Inline().Replace(Marker().Replace(line, ""),
                    m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value
                        : m.Groups[3].Success ? m.Groups[3].Value : m.Groups[5].Value), spoiler));
        }
        return lines;
    }

    static bool Has(string text, string word) => Compare.IndexOf(text, word, Loose) >= 0;

    /// <summary>Every page with each word of <paramref name="query"/> somewhere in it, in wiki order. An empty query finds them all.</summary>
    public static IEnumerable<Hit> Find(string query, bool spoilers)
    {
        var words = Words(query);
        foreach (var page in Pages)
        {
            var lines = page.Lines.Where(l => spoilers || !l.Spoiler).Select(l => l.Text).ToList();
            if (!words.All(w => lines.Any(l => Has(l, w))))
                continue;
            // Where the whole phrase is there, light just that: "the game has been cleared" shouldn't paint every "the" yellow.
            var phrase = string.Join(' ', words);
            var marks = words.Length > 1 && lines.Any(l => Has(l, phrase)) ? [phrase] : words;
            var word = marks.MaxBy(m => m.Length);
            // The first line is the title, which the list shows anyway.
            var line = word is null ? null : lines.Skip(1).FirstOrDefault(l => Has(l, word));
            yield return new Hit(page, line is null ? "" : Snippet(line, word!), marks);
        }
    }

    static string Snippet(string line, string word)
    {
        var at = Compare.IndexOf(line, word, Loose);
        var from = Math.Max(0, at - 30);
        // Start on a whole word, so a snippet never opens on "…ayonnaise".
        if (from > 0 && line.IndexOf(' ', from) is var space and >= 0 && space < at)
            from = space + 1;
        var to = Math.Min(line.Length, at + 70);
        return (from > 0 ? "…" : "") + line[from..to].Trim() + (to < line.Length ? "…" : "");
    }

    /// <summary>A link's target goes to <paramref name="open"/>: another page's name, or a web address.</summary>
    /// <returns>The document, and the first highlighted word of <paramref name="marks"/> that's on show, to scroll to.</returns>
    public static (FlowDocument Document, TextElement? Mark) Render(Page page, Action<string> open, string[] marks, bool spoilers)
    {
        var document = new FlowDocument
        {
            FontFamily = SystemFonts.MessageFontFamily,
            FontSize = 14,
            PagePadding = new Thickness(20, 12, 20, 20),
            MaxPageWidth = 780,
            TextAlignment = TextAlignment.Left,
        };
        TextElement? first = null;
        var hidden = false;
        var blocks = document.Blocks;
        Paragraph? paragraph = null;
        List? list = null;
        Section? quote = null;
        foreach (var line in page.Text.Split('\n'))
        {
            if (line.Trim().Length == 0)
            {
                paragraph = null;
                list = null;
                quote = null;
            }
            else if (Fence().Match(line) is { Success: true } fence)
            {
                paragraph = null;
                list = null;
                quote = null;
                blocks = fence.Groups[1].Success ? Open(fence.Groups[1].Value, fence.Groups[2].Value) : document.Blocks;
                hidden = fence.Groups[1].Value == "spoiler" && !spoilers;
            }
            else if (Heading().Match(line) is { Success: true } heading)
            {
                var level = heading.Groups[1].Length;
                var block = new Paragraph { FontWeight = FontWeights.SemiBold, FontSize = level switch { 1 => 24, 2 => 18, _ => 15 },
                    Margin = new Thickness(0, level == 1 ? 0 : 14, 0, 4) };
                Add(block.Inlines, heading.Groups[2].Value);
                blocks.Add(block);
                paragraph = null;
                list = null;
                quote = null;
            }
            else if (Quote().Match(line) is { Success: true } quoted)
            {
                if (quote is null)
                {
                    quote = new Section { BorderBrush = Brushes.LightSteelBlue, BorderThickness = new Thickness(3, 0, 0, 0),
                        Padding = new Thickness(12, 2, 0, 2), Margin = new Thickness(0, 2, 0, 10) };
                    blocks.Add(quote);
                }
                var text = quoted.Groups[1].Value;
                // The "— Progressive 1" line under a quote says where it's from.
                var block = text.StartsWith("— ")
                    ? new Paragraph { Margin = new Thickness(0, 2, 0, 0), FontSize = 12.5, Foreground = Brushes.Gray }
                    : new Paragraph { Margin = new Thickness(0, 0, 0, 2) };
                Add(block.Inlines, text);
                quote.Blocks.Add(block);
                paragraph = null;
                list = null;
            }
            else if (Item().Match(line) is { Success: true } item)
            {
                var marker = item.Groups[2].Value == "-" ? TextMarkerStyle.Disc : TextMarkerStyle.Decimal;
                var target = list;
                // An indented item belongs to a list inside the item above it.
                if (item.Groups[1].Length > 0 && list?.ListItems.LastListItem is { } parent)
                {
                    if (parent.Blocks.LastBlock is not List inner)
                        parent.Blocks.Add(inner = new List { MarkerStyle = marker, Margin = new Thickness(0, 2, 0, 2) });
                    target = inner;
                }
                else if (list is null || list.MarkerStyle != marker)
                {
                    list = target = new List { MarkerStyle = marker, Margin = new Thickness(0, 2, 0, 8) };
                    blocks.Add(list);
                }
                var text = new Paragraph { Margin = new Thickness(0, 0, 0, 3) };
                Add(text.Inlines, item.Groups[3].Value);
                target!.ListItems.Add(new ListItem(text));
                paragraph = null;
                quote = null;
            }
            else if (paragraph is null)
            {
                paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 8) };
                Add(paragraph.Inlines, line);
                blocks.Add(paragraph);
                list = null;
                quote = null;
            }
            else
            {
                paragraph.Inlines.Add(new Run(" "));
                Add(paragraph.Inlines, line);
            }
        }
        return (document, first);

        BlockCollection Open(string kind, string title)
        {
            var section = new Section { Background = Tint, Padding = new Thickness(12, 8, 12, 4), Margin = new Thickness(0, 4, 0, 12) };
            if (kind == "note")
            {
                if (title.Length > 0)
                {
                    var label = new Paragraph { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
                    Add(label.Inlines, title);
                    section.Blocks.Add(label);
                }
                document.Blocks.Add(section);
                return section.Blocks;
            }
            // A spoiler is a link that slots its block in under itself, or takes it back out.
            var header = new Paragraph { Margin = new Thickness(0, 4, 0, 8) };
            var link = new Hyperlink { ToolTip = "Click to show or hide" };
            link.Inlines.Add(new Run("Spoiler: "));
            link.Inlines.AddRange(Runs(title));
            link.Click += (_, _) =>
            {
                if (section.Parent is null)
                    header.SiblingBlocks!.InsertAfter(header, section);
                else
                    header.SiblingBlocks!.Remove(section);
            };
            header.Inlines.Add(link);
            document.Blocks.Add(header);
            if (spoilers)
                document.Blocks.Add(section);
            return section.Blocks;
        }

        void Add(InlineCollection inlines, string text)
        {
            var at = 0;
            foreach (Match match in Inline().Matches(text))
            {
                inlines.AddRange(Runs(text[at..match.Index]));
                if (match.Groups[1].Success)
                {
                    var bold = new Bold();
                    bold.Inlines.AddRange(Runs(match.Groups[1].Value));
                    inlines.Add(bold);
                }
                else if (match.Groups[5].Success)
                {
                    var italic = new Italic();
                    italic.Inlines.AddRange(Runs(match.Groups[5].Value));
                    inlines.Add(italic);
                }
                else if (match.Groups[2].Success)
                {
                    var code = new Span { FontFamily = new FontFamily("Consolas"), Background = Brushes.WhiteSmoke };
                    code.Inlines.AddRange(Runs(match.Groups[2].Value));
                    inlines.Add(code);
                }
                else
                {
                    var target = match.Groups[4].Value;
                    var link = new Hyperlink { ToolTip = target };
                    link.Inlines.AddRange(Runs(match.Groups[3].Value));
                    link.Click += (_, _) => open(target);
                    inlines.Add(link);
                }
                at = match.Index + match.Length;
            }
            inlines.AddRange(Runs(text[at..]));
        }

        // Plain text, with every search word lit up. Kana and width don't change a match's length much, but they can, so the
        // length comes back from the comparer instead of from the word.
        List<Inline> Runs(string text)
        {
            var runs = new List<Inline>();
            var at = 0;
            while (true)
            {
                int hit = -1, length = 0;
                foreach (var word in marks)
                {
                    var index = Compare.IndexOf(text.AsSpan(at), word, Loose, out var matched);
                    if (index >= 0 && (hit < 0 || index < hit))
                        (hit, length) = (index, matched);
                }
                if (hit < 0 || length == 0)
                    break;
                if (hit > 0)
                    runs.Add(new Run(text.Substring(at, hit)));
                var run = new Run(text.Substring(at + hit, length)) { Background = Highlight };
                if (!hidden)
                    first ??= run;
                runs.Add(run);
                at += hit + length;
            }
            if (at < text.Length)
                runs.Add(new Run(text[at..]));
            return runs;
        }
    }
}
