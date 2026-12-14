using DexterRiskGate.Shared;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;

namespace DexterRiskGate.Desktop;

public partial class RiskSettingsWindow : GateWindow
{
    private readonly string path;
    private AdvancedRisk? advanced;
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");
    public RiskSettingsWindow(string path)
    {
        InitializeComponent();
        UseTheme(UiTheme.ForWindow(nameof(RiskSettingsWindow)));
        Title = BuildInfo.WithVersion(Title);
        this.path = path;
        try { ShowValues(RiskPolicyFile.Read(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            ShowValues(RiskLimits.Default);
            IssueText.Text = "Saved policy unavailable. Defaults are shown but have not been applied.";
        }
    }
    private void ShowValues(RiskLimits limits)
    {
        advanced = limits.Advanced;
        NotionalBox.Text = limits.MaxNotional.ToString("0.############", CultureInfo.InvariantCulture);
        RiskBox.Text = limits.MaxStopDistanceRisk.ToString("0.############", CultureInfo.InvariantCulture);
        AgeBox.Text = limits.MaxSnapshotAgeSeconds.ToString(CultureInfo.InvariantCulture);
        LiquidityBox.IsChecked = limits.RequireLiquidity;
        EquityBox.Text = limits.ReplayEquity?.ToString("G29", CultureInfo.InvariantCulture) ?? "";
        PercentBox.Text = limits.MaxRiskPerTradePercent?.ToString("G29", CultureInfo.InvariantCulture) ?? "";
    }
    private void Advanced_Click(object sender, RoutedEventArgs e)
    {
        var editor = new AdvancedSettingsWindow(advanced ?? new AdvancedRisk()) { Owner = this };
        if (editor.ShowDialog() == true)
        {
            advanced = editor.Result;
            IssueText.Text = "Position rules updated in the form. Select Save to apply.";
        }
    }
    private void Defaults_Click(object sender, RoutedEventArgs e)
    {
        ShowValues(RiskLimits.Default with { Advanced = advanced is not null ? new AdvancedRisk() : null });
        IssueText.Text = "Defaults loaded in the form. Select Save to apply.";
    }
    private static bool TryDecimal(string text, out decimal result)
    {
        const NumberStyles style = NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign;
        text = text.Trim();
        return decimal.TryParse(text, style, Ru, out result) ||
            decimal.TryParse(text, style, CultureInfo.InvariantCulture, out result);
    }
    private static bool TryOptionalDecimal(string text, out decimal? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!TryDecimal(text, out var value)) return false;
        result = value;
        return true;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!TryDecimal(NotionalBox.Text, out var notional) ||
            !TryDecimal(RiskBox.Text, out var risk) ||
            !int.TryParse(AgeBox.Text.Trim(), NumberStyles.None, Ru, out var age))
        {
            IssueText.Text = "Enter numeric limits and a whole number of seconds for snapshot age.";
            return;
        }
        if (!TryOptionalDecimal(EquityBox.Text, out var equity) ||
            !TryOptionalDecimal(PercentBox.Text, out var percent))
        {
            IssueText.Text = "Enter numbers for simulated equity and risk percentage.";
            return;
        }
        try
        {
            RiskPolicyFile.Save(path, new RiskLimits(notional, risk, age, LiquidityBox.IsChecked == true, equity, percent, advanced));
            DialogResult = true;
        }
        catch (InvalidDataException ex) { IssueText.Text = ex.Message; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            IssueText.Text = "Could not save settings. Check access to the data folder.";
        }
    }
}

