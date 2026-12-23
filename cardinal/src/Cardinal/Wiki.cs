using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Cardinal;

/// <summary>Cardinal's built-in help: Markdown pages baked into the exe, drawn as a FlowDocument.</summary>
/// <remarks>Only the Markdown the pages use: headings, paragraphs, bullet and numbered lists one level deep, bold, code and links.</remarks>
public static partial class Wiki
{
    public sealed record Page(string Name, string Title, string Text);

    // The order they're listed in. Each one is Wiki/NAME.md.
    static readonly string[] Names = ["github", "coming-soon"];

    public static IReadOnlyList<Page> Pages { get; } = [.. Names.Select(Read)];

    static Page Read(string name)
    {
        using var stream = typeof(Wiki).Assembly.GetManifestResourceStream($"Cardinal.Wiki.{name}.md")!;
        var text = new StreamReader(stream).ReadToEnd().Replace("\r", "");
        return new Page(name, text[..text.IndexOf('\n')].TrimStart('#', ' '), text);
    }

    [GeneratedRegex(@"^(#{1,3}) (.*)$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^( *)(-|\d+\.) (.*)$")]
    private static partial Regex Item();

    [GeneratedRegex(@"\*\*(.+?)\*\*|`([^`]+)`|\[([^\]]+)\]\(([^)]+)\)")]
    private static partial Regex Inline();

    /// <summary>A link's target goes to <paramref name="open"/>: another page's name, or a web address.</summary>
    public static FlowDocument Render(Page page, Action<string> open)
    {
        var document = new FlowDocument
        {
            FontFamily = SystemFonts.MessageFontFamily,
            FontSize = 14,
            PagePadding = new Thickness(20, 12, 20, 20),
            MaxPageWidth = 780,
            TextAlignment = TextAlignment.Left,
        };
        Paragraph? paragraph = null;
        List? list = null;
        foreach (var line in page.Text.Split('\n'))
        {
            if (line.Trim().Length == 0)
            {
                paragraph = null;
                list = null;
            }
            else if (Heading().Match(line) is { Success: true } heading)
            {
                var level = heading.Groups[1].Length;
                var block = new Paragraph { FontWeight = FontWeights.SemiBold, FontSize = level switch { 1 => 24, 2 => 18, _ => 15 },
                    Margin = new Thickness(0, level == 1 ? 0 : 14, 0, 4) };
                AddInlines(block.Inlines, heading.Groups[2].Value, open);
                document.Blocks.Add(block);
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
                    document.Blocks.Add(list);
                }
                var text = new Paragraph { Margin = new Thickness(0, 0, 0, 3) };
                AddInlines(text.Inlines, item.Groups[3].Value, open);
                target!.ListItems.Add(new ListItem(text));
                paragraph = null;
            }
            else if (paragraph is null)
            {
                paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 8) };
                AddInlines(paragraph.Inlines, line, open);
                document.Blocks.Add(paragraph);
                list = null;
            }
            else
            {
                paragraph.Inlines.Add(new Run(" "));
                AddInlines(paragraph.Inlines, line, open);
            }
        }
        return document;
    }

    static void AddInlines(InlineCollection inlines, string text, Action<string> open)
    {
        var at = 0;
        foreach (Match match in Inline().Matches(text))
        {
            inlines.Add(new Run(text[at..match.Index]));
            if (match.Groups[1].Success)
                inlines.Add(new Bold(new Run(match.Groups[1].Value)));
            else if (match.Groups[2].Success)
                inlines.Add(new Run(match.Groups[2].Value) { FontFamily = new FontFamily("Consolas"), Background = Brushes.WhiteSmoke });
            else
            {
                var target = match.Groups[4].Value;
                var link = new Hyperlink(new Run(match.Groups[3].Value)) { ToolTip = target };
                link.Click += (_, _) => open(target);
                inlines.Add(link);
            }
            at = match.Index + match.Length;
        }
        inlines.Add(new Run(text[at..]));
    }
}
