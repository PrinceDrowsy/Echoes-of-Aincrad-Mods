using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Cardinal.Mods;

namespace Cardinal;

/// <summary>
/// A new NPC's whole look on one page, grouped the way people think about a face: who, what they wear, face, body,
/// colours. It only collects what changed; the caller hands that to NpcLook, so every check happens in one place.
/// </summary>
public partial class NpcLookWindow : Window
{
    const string None = "(none)";

    // The game's names for the slots say how it builds a character, not what a modder sees, so the meshes get plain ones.
    static readonly Dictionary<string, string> Labels = new()
    {
        ["MeshScale"] = "Size", ["HeadMesh"] = "Head", ["HeadGearMesh"] = "Hair", ["HeadDressMesh"] = "Hat or ornament",
        ["BodyMesh"] = "Outfit", ["GlovesMesh"] = "Gloves", ["LowerMesh"] = "Lower half", ["Pupil"] = "Eyes",
        ["CustomColorSkin"] = "Skin", ["CustomColorLip"] = "Lips", ["CustomColorEye"] = "Eyeline", ["CustomColorBeard"] = "Beard",
    };

    readonly Dictionary<string, (string Shown, Func<string> Entered)> fields = [];

    /// <summary>Only the fields the modder changed, ready for NpcLook.Set.</summary>
    public Dictionary<string, string> Changes { get; } = [];

    public NpcLookWindow(int id, IReadOnlyList<string> names, IReadOnlyDictionary<string, string> look, Func<string, IReadOnlyList<string>> choices)
    {
        InitializeComponent();
        Title = $"Look of NPC {id}";
        Intro.Text = $"Everything about how NPC {id} looks. Meshes and face parts list what the game has; type a path to use " +
                     "one from elsewhere. The first new mesh gives the NPC parts of its own, so the NPC it copied keeps its face. " +
                     "Hover a name to see the game's own field, as npc look on the command line takes it.";
        var face = names.Where(n => n != "Kind" && !NpcLook.Meshes.Contains(n) && !NpcLook.IsColour(n) && choices(n).Count > 0).ToList();
        var groups = new (string Title, IEnumerable<string> Fields)[]
        {
            ("Who", ["Kind", "MeshScale"]),
            ("What they wear", NpcLook.Meshes),
            ("Face", face),
            ("Body", names.Where(n => n is not ("Kind" or "MeshScale") && !NpcLook.Meshes.Contains(n) && !face.Contains(n) && !NpcLook.IsColour(n))),
            ("Colours", names.Where(NpcLook.IsColour)),
        };
        foreach (var (title, group) in groups)
        {
            Row(new TextBlock { Text = title, FontWeight = FontWeights.Bold, Margin = new Thickness(0, Fields.RowDefinitions.Count == 0 ? 0 : 12, 0, 4) }, null);
            foreach (var name in group.Where(names.Contains))
                Add(name, look.GetValueOrDefault(name) ?? "", choices(name));
        }
    }

    void Add(string name, string value, IReadOnlyList<string> choices)
    {
        var label = new TextBlock { Text = Label(name), ToolTip = name, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 12, 2) };
        if (NpcLook.IsColour(name))
        {
            var box = new TextBox { Text = value, Width = 90, Margin = new Thickness(0, 2, 6, 2) };
            var swatch = new Border { Width = 28, Height = 18, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 6, 0) };
            var pick = new Button { Content = "Pick...", Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 2, 0, 2) };
            void Paint() => swatch.Background = Parse(box.Text) is { } c ? new SolidColorBrush(c) : Brushes.Transparent;
            box.TextChanged += (_, _) => Paint();
            pick.Click += (_, _) =>
            {
                if (ColourDialog.Pick(this, Parse(box.Text) ?? Colors.White) is { } c)
                    box.Text = $"{c.R:X2}{c.G:X2}{c.B:X2}" + (box.Text.Length == 8 ? box.Text[6..] : "");
            };
            Paint();
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(box);
            line.Children.Add(swatch);
            line.Children.Add(pick);
            Row(label, line);
            fields[name] = (value, () => box.Text.Trim());
        }
        else if (choices.Count > 0)
        {
            // Meshes show by name, which npc look takes too; a typed path still works for one outside the usual folders.
            var mesh = NpcLook.Meshes.Contains(name);
            var shown = mesh ? value.Length == 0 ? None : Short(value) : value;
            var combo = new ComboBox { IsEditable = true, Margin = new Thickness(0, 2, 0, 2), Text = shown };
            combo.ItemsSource = mesh ? choices.Select(Short).Prepend(None).ToList() : choices;
            combo.Text = shown;
            Row(label, combo);
            fields[name] = (shown, () => combo.Text.Trim());
        }
        else
        {
            var box = new TextBox { Text = value, Margin = new Thickness(0, 2, 0, 2) };
            Row(label, box);
            fields[name] = (value, () => box.Text.Trim());
        }
    }

    void Row(UIElement first, UIElement? second)
    {
        Fields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var row = Fields.RowDefinitions.Count - 1;
        Grid.SetRow(first, row);
        Fields.Children.Add(first);
        if (second is null)
        {
            Grid.SetColumnSpan(first, 2);
            return;
        }
        Grid.SetRow(second, row);
        Grid.SetColumn(second, 1);
        Fields.Children.Add(second);
    }

    static string Label(string name) => Labels.GetValueOrDefault(name)
        ?? CamelCase().Replace(name.Replace("CustomColor", " "), " $1").Trim().Replace("  ", " ");

    static string Short(string path) => path[(path.LastIndexOf('/') + 1)..];

    static Color? Parse(string hex) =>
        hex.Length is 6 or 8 && uint.TryParse(hex[..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)
            ? Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)
            : null;

    void ApplyClicked(object sender, RoutedEventArgs e)
    {
        Changes.Clear();
        foreach (var (name, (shown, entered)) in fields)
        {
            var now = entered();
            if (now != shown)
                Changes[name] = now == None ? "" : now;
        }
        DialogResult = true;
    }

    [GeneratedRegex(@"(?<=[a-z])([A-Z])")]
    private static partial Regex CamelCase();
}

/// <summary>Windows' own colour picker, the one Paint uses, without pulling in all of WinForms for it.</summary>
static class ColourDialog
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ChooseColor
    {
        public int Size;
        public IntPtr Owner, Instance;
        public int Result;
        public IntPtr Custom;
        public int Flags;
        public IntPtr Data, Hook, Template;
    }

    [DllImport("comdlg32.dll", EntryPoint = "ChooseColorW")]
    static extern bool Show(ref ChooseColor choose);

    // Sixteen remembered colours, kept for as long as Cardinal runs, like Paint's. They start white, not as whatever the
    // memory held.
    static readonly IntPtr Custom = Blank();

    static IntPtr Blank()
    {
        var custom = Marshal.AllocHGlobal(16 * sizeof(int));
        for (var i = 0; i < 16; i++)
            Marshal.WriteInt32(custom, i * sizeof(int), 0xFFFFFF);
        return custom;
    }

    public static Color? Pick(Window owner, Color start)
    {
        const int FullOpen = 0x2, RgbInit = 0x1;
        var choose = new ChooseColor
        {
            Size = Marshal.SizeOf<ChooseColor>(), Owner = new WindowInteropHelper(owner).Handle, Custom = Custom,
            Result = start.R | start.G << 8 | start.B << 16, Flags = FullOpen | RgbInit,
        };
        return Show(ref choose) ? Color.FromRgb((byte)choose.Result, (byte)(choose.Result >> 8), (byte)(choose.Result >> 16)) : null;
    }
}
