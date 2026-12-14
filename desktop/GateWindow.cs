using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Shell;

namespace DexterRiskGate.Desktop;

public class GateWindow : Window, INotifyPropertyChanged
{
    public static RoutedCommand ToggleTheme { get; } = new(nameof(ToggleTheme), typeof(GateWindow));
    public static RoutedCommand ToggleMaximize { get; } = new(nameof(ToggleMaximize), typeof(GateWindow));
    private UiTheme theme = UiTheme.Dashboard;
    public string ThemeLabel => theme.IsLight ? "Theme: Light" : "Theme: Dark";
    public string MaximizeLabel => WindowState == WindowState.Maximized ? "Restore" : "Maximize";
    public string MaximizeGlyph => WindowState == WindowState.Maximized ? "\u2750" : "\u25a1";
    public event PropertyChangedEventHandler? PropertyChanged;

    public GateWindow()
    {
        SetResourceReference(TemplateProperty, "GateWindowTemplate");
        SetResourceReference(BackgroundProperty, "UiCanvas");
        SetResourceReference(ForegroundProperty, "UiInk");
        Language = XmlLanguage.GetLanguage("en-US");
        WindowStyle = WindowStyle.None;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 39, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0)
        });
        CommandBindings.Add(new CommandBinding(SystemCommands.CloseWindowCommand, (_, _) => Close()));
        CommandBindings.Add(new CommandBinding(SystemCommands.MinimizeWindowCommand, (_, _) =>
        {
            // Minimizing an owned modal dialog alone strands its disabled owner.
            Window top = this;
            while (top.Owner is not null) top = top.Owner;
            SystemCommands.MinimizeWindow(top);
        }));
        CommandBindings.Add(new CommandBinding(ToggleMaximize, (_, _) =>
        {
            if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
            else SystemCommands.MaximizeWindow(this);
        }));
        CommandBindings.Add(new CommandBinding(ToggleTheme, (_, _) =>
        {
            if (!theme.Toggle())
                ShowPrompt(this, "Theme preference", "The theme changed for this session, but the preference could not be saved.", false);
        }));
        theme.Changed += ThemeChanged;
        Closed += (_, _) => theme.Changed -= ThemeChanged;
        StateChanged += (_, _) =>
        {
            PropertyChanged?.Invoke(this, new(nameof(MaximizeLabel)));
            PropertyChanged?.Invoke(this, new(nameof(MaximizeGlyph)));
        };
    }

    internal void UseTheme(UiTheme scope)
    {
        if (ReferenceEquals(theme, scope)) return;
        theme.Changed -= ThemeChanged;
        if (!ReferenceEquals(theme, UiTheme.Dashboard)) Resources.MergedDictionaries.Remove(theme.Resources);
        theme = scope;
        if (!ReferenceEquals(theme, UiTheme.Dashboard)) Resources.MergedDictionaries.Add(theme.Resources);
        theme.Changed += ThemeChanged;
        ThemeChanged();
    }

    private void ThemeChanged() => PropertyChanged?.Invoke(this, new(nameof(ThemeLabel)));

    internal static bool Confirm(Window owner, string message, string title) => ShowPrompt(owner, title, message, true);

    private static bool ShowPrompt(Window owner, string title, string message, bool confirm)
    {
        var dialog = new GateWindow
        {
            Owner = owner, Title = BuildInfo.WithVersion(title), Width = 505, Height = 275,
            MinWidth = 380, MinHeight = 235, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };
        dialog.UseTheme(UiTheme.ForWindow("Prompt-" + title));
        var content = new DockPanel { Margin = new Thickness(22) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(buttons, Dock.Bottom);
        content.Children.Add(buttons);
        var cancel = new Button { Content = confirm ? "Cancel" : "OK", IsCancel = true, IsDefault = true, MinWidth = 80 };
        buttons.Children.Add(cancel);
        if (confirm)
        {
            var accept = new Button { Content = "Confirm", MinWidth = 80, Margin = new Thickness(8, 0, 0, 0) };
            accept.Click += (_, _) => dialog.DialogResult = true;
            buttons.Children.Add(accept);
        }
        var info = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        info.Children.Add(new TextBlock { Text = title, FontSize = 19, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        info.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(new ScrollViewer { Content = info, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        dialog.Content = content;
        dialog.Loaded += (_, _) => cancel.Focus();
        return dialog.ShowDialog() == true;
    }
}
