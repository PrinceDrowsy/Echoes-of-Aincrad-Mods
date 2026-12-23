using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace Cardinal;

/// <summary>One wiki page in a window of its own, for the "how this works" links in Cardinal's dialogs.</summary>
/// <remarks>Shown with Show, not ShowDialog: a window opened while a dialog is up stays usable, so the page sits right
/// beside the dialog it explains instead of hiding behind it on the Wiki tab.</remarks>
public sealed class WikiWindow : Window
{
    readonly FlowDocumentScrollViewer view = new() { IsToolBarVisible = false };

    WikiWindow(Window owner)
    {
        Owner = owner;
        Width = 820;
        Height = 700;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Content = view;
    }

    /// <summary>Opens the page named <paramref name="name"/> (Wiki/NAME.md) beside <paramref name="owner"/>.</summary>
    public static void Open(Window owner, string name) => new WikiWindow(owner).Go(name);

    void Go(string target)
    {
        if (Wiki.Pages.FirstOrDefault(p => p.Name == target) is not { } page)
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return;
        }
        Title = page.Title + " - Cardinal wiki";
        view.Document = Wiki.Render(page, Go, [], false).Document;
        if (!IsVisible)
            Show();
    }
}

/// <summary>
/// Makes a Hyperlink in a dialog open a wiki page beside it: <c>&lt;Hyperlink local:WikiLink.Page="hangers"&gt;</c>.
/// One attached property instead of a click handler in every window.
/// </summary>
public static class WikiLink
{
    public static readonly DependencyProperty PageProperty = DependencyProperty.RegisterAttached(
        "Page", typeof(string), typeof(WikiLink), new PropertyMetadata(null, (target, change) =>
        {
            if (target is System.Windows.Documents.Hyperlink link && change.OldValue is null)
                link.Click += (_, _) => WikiWindow.Open(Window.GetWindow(link), GetPage(link));
        }));

    public static string GetPage(DependencyObject target) => (string)target.GetValue(PageProperty);

    public static void SetPage(DependencyObject target, string page) => target.SetValue(PageProperty, page);
}
