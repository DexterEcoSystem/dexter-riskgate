using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Data;

namespace DexterRiskGate.Desktop;

internal sealed class UiTheme
{
    private readonly string preference;
    internal static UiTheme Dashboard { get; private set; } = null!;
    internal static UiTheme Hermes { get; private set; } = null!;
    internal static UiTheme Market { get; private set; } = null!;
    private static readonly Dictionary<string, UiTheme> OtherScopes = new(StringComparer.Ordinal);
    internal ResourceDictionary Resources { get; }

    internal static UiTheme ForWindow(string key)
    {
        if (!OtherScopes.TryGetValue(key, out var scope))
        {
            // Keys are internal window types or fixed in-app confirmation titles.
            var fileKey = string.Concat(key.Where(c => char.IsAsciiLetterOrDigit(c))).ToLowerInvariant();
            scope = new("ui-theme-" + fileKey + ".txt", false, new ResourceDictionary());
            OtherScopes.Add(key, scope);
        }
        return scope;
    }
    private static readonly Dictionary<string, (string Dark, string Light)> Colors = new()
    {
        ["Canvas"] = ("#0D141C", "#EDF2F8"),
        ["Surface"] = ("#15212C", "#FFFFFF"),
        ["Field"] = ("#0F1923", "#FFFFFF"),
        ["Alt"] = ("#1A2A38", "#F3F6FB"),
        ["Header"] = ("#22364A", "#E0E9F4"),
        ["Ink"] = ("#EDF3FA", "#1C2B3D"),
        ["Subtle"] = ("#B1C0D0", "#4D5F74"),
        ["Success"] = ("#70E7BA", "#086C4E"),
        ["Danger"] = ("#FFA6AD", "#A32140"),
        ["Accent"] = ("#A9C8FF", "#1955B3"),
        ["Border"] = ("#3C526B", "#A5B7CC"),
        ["Button"] = ("#213449", "#E4EDF8"),
        ["Hover"] = ("#2D4966", "#D1E3FA"),
        ["DangerSurface"] = ("#522A35", "#FFDCE1"),
        ["Gold"] = ("#F4BF26", "#775100"),
        ["GoldSurface"] = ("#4E431F", "#FFEAB6"),
        ["BidSurface"] = ("#203A35", "#D7F3E9"),
        ["AskSurface"] = ("#3B2934", "#FBE1E8"),
        ["ChartBg"] = ("#15191F", "#FFFFFF"),
        ["ChartGrid"] = ("#2E3744", "#DCE4EE"),
        ["UpVolume"] = ("#216853", "#94D5BF"),
        ["DownVolume"] = ("#693340", "#E4A0AE"),
        ["Violet"] = ("#B282F7", "#7547B2"),
    };
    private readonly Dictionary<string, SolidColorBrush> Brushes = new();
    // WPF freezes brushes used by templates unless they have a live binding.
    private sealed class ThemeColor : DependencyObject
    {
        public static readonly DependencyProperty ValueProperty =
            DependencyProperty.Register(nameof(Value), typeof(Color), typeof(ThemeColor));
        public Color Value { get => (Color)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    }

    private readonly Dictionary<string, ThemeColor> Sources = new();
    internal bool IsLight { get; private set; }
    internal event Action? Changed;

    internal static void Initialize(ResourceDictionary resources)
    {
        Dashboard = new("ui-theme.txt", defaultLight: false, resources);
        Hermes = new("ui-theme-hermes.txt", defaultLight: true, new ResourceDictionary());
        Market = new("ui-theme-market.txt", defaultLight: false, new ResourceDictionary());
    }

    private UiTheme(string file, bool defaultLight, ResourceDictionary resources)
    {
        Resources = resources;
        preference = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DexterRiskGate", file);
        IsLight = defaultLight;
        try
        {
            if (File.Exists(preference))
                IsLight = File.ReadAllText(preference).Trim() switch { "Light" => true, "Dark" => false, _ => defaultLight };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        foreach (var (key, colors) in Colors)
        {
            var source = new ThemeColor { Value = ToColor(IsLight ? colors.Light : colors.Dark) };
            var brush = new SolidColorBrush();
            BindingOperations.SetBinding(brush, SolidColorBrush.ColorProperty, new Binding(nameof(ThemeColor.Value)) { Source = source, Mode = BindingMode.OneWay });
            Sources[key] = source;
            Brushes[key] = brush;
            resources["Ui" + key] = brush;
        }
        foreach (var (key, role) in new (ResourceKey, string)[]
        {
            (SystemColors.WindowBrushKey,"Field"), (SystemColors.WindowTextBrushKey,"Ink"),
            (SystemColors.ControlBrushKey,"Surface"), (SystemColors.ControlTextBrushKey,"Ink"),
            (SystemColors.MenuBrushKey,"Surface"), (SystemColors.MenuTextBrushKey,"Ink"),
            (SystemColors.HighlightBrushKey,"Hover"), (SystemColors.HighlightTextBrushKey,"Ink"),
            (SystemColors.InactiveSelectionHighlightBrushKey,"Alt"),
            (SystemColors.InactiveSelectionHighlightTextBrushKey,"Ink"),
            (SystemColors.ControlDarkBrushKey,"Border"), (SystemColors.GrayTextBrushKey,"Subtle")
        })
            resources[key] = Brushes[role];
    }

    private static Color ToColor(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    internal static SolidColorBrush Get(string key) => Dashboard.Brush(key);
    internal SolidColorBrush Brush(string key) => Brushes[key];

    internal bool Toggle()
    {
        IsLight = !IsLight;
        foreach (var (key, colors) in Colors)
            Sources[key].Value = ToColor(IsLight ? colors.Light : colors.Dark);
        Changed?.Invoke();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(preference)!);
            File.WriteAllText(preference, IsLight ? "Light" : "Dark");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
