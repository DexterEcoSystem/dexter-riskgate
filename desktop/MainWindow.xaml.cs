using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace DexterRiskGate.Desktop;

public partial class MainWindow : GateWindow
{
    private static readonly HttpClient Api = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
    {
        BaseAddress = new Uri("http://127.0.0.1:5077/"),
        Timeout = TimeSpan.FromSeconds(4)
    };
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(5) };
    private Dashboard? latest;
    private string? viewKey;
    private bool fetching, sending, starting, available, canStart;

    public MainWindow()
    {
        InitializeComponent();
        Title = BuildInfo.WithVersion(Title);
        timer.Tick += async (_, _) => await RefreshAsync();
        Loaded += async (_, _) => { timer.Start(); await RefreshAsync(); };
        Closed += (_, _) => { timer.Stop(); lifetime.Cancel(); };
    }

    private async Task RefreshAsync()
    {
        if (fetching || lifetime.IsCancellationRequested) return;
        fetching = true;
        try
        {
            var data = await Api.GetFromJsonAsync<Dashboard>("v1/dashboard", lifetime.Token);
            if (data is null || data.Mode != "replay") throw new InvalidDataException("Unexpected connector mode.");
            latest = data;
            available = data.JournalAvailable && data.PolicyAvailable;
            canStart = false;
            Status(!data.JournalAvailable ? "Journal unavailable" : !data.PolicyAvailable ? "Policy unavailable" : "Connector online", available);
            PolicyText.Text = $"Policy: {data.PolicyVersion} | Journal: {data.Passed} passed / {data.Rejected} blocked";
            controlsOnline = data.JournalAvailable;
            RenderRisk(available ? data : null);
            RenderRows();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidDataException or NotSupportedException)
        {
            if (lifetime.IsCancellationRequested) return;
            available = controlsOnline = false;
            RenderRisk(null);
            canStart = ex is HttpRequestException { StatusCode: null } || ex is OperationCanceledException;
            Status(latest is null ? "Connector offline" : "Offline · showing last known data", false);
        }
        finally { fetching = false; Controls(); }
    }

    private void Status(string value, bool ok)
    {
        StatusText.Text = value;
        StatusText.Foreground = Brush(ok ? "Mint" : "Rose");
    }

    private Brush Brush(string key) => UiTheme.Get(key switch { "Mint" => "Success", "Rose" => "Danger", _ => "Subtle" });
    private void Controls()
    {
        if (lifetime.IsCancellationRequested) return;
        StartButton.Visibility = canStart ? Visibility.Visible : Visibility.Collapsed;
        StartButton.IsEnabled = !starting;
        ControlButtons();
        ApproveButton.IsEnabled = !sending && available && AuditGrid.SelectedItem is DisplayRow selected &&
            selected.Item.Decision.Reason == "approval_required" && selected.Item.Proposal.Action is (null or "open" or "reserve");
    }
    private void Report(string message, string color = "Muted")
    {
        FeedbackText.Text = message;
        FeedbackText.Foreground = Brush(color);
    }

    private async void RiskSettings_Click(object sender, RoutedEventArgs e)
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", ".."));
        var popup = new RiskSettingsWindow(Path.Combine(root, "data", "risk-policy.json")) { Owner = this };
        if (popup.ShowDialog() == true)
        {
            await RefreshAsync();
            Report("Settings saved. They apply to new orders.", "Mint");
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (AuditGrid is not null) RenderRows();
    }
    private void RenderRows()
    {
        if (latest is null) return;
        var filter = FilterBox.SelectedIndex switch { 1 => "pass", 2 => "reject", _ => null };
        var matching = latest.Recent.Where(x => filter is null || x.Decision.Outcome == filter).ToArray();
        var key = (filter ?? "*") + ":" + string.Join('|', matching.Select(x => x.Proposal.RequestId));
        CountText.Text = $"{matching.Length} of {latest.Recent.Length} recent";
        if (viewKey == key) return;
        viewKey = key;
        var prior = (AuditGrid.SelectedItem as DisplayRow)?.Item.Proposal.RequestId;
        var display = matching.Select(x => new DisplayRow(x)).ToArray();
        AuditGrid.ItemsSource = display;
        AuditGrid.SelectedItem = display.FirstOrDefault(x => x.Item.Proposal.RequestId == prior);
        if (AuditGrid.SelectedItem is null) DetailsText.Text = "Select a row in the journal.";
    }
    private void Audit_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DetailsText is null || ChecksGrid is null) return;
        RenderChecks((AuditGrid.SelectedItem as DisplayRow)?.Item);
        ApproveButton.IsEnabled = !sending && available && AuditGrid.SelectedItem is DisplayRow candidate &&
            candidate.Item.Decision.Reason == "approval_required" && candidate.Item.Proposal.Action is (null or "open" or "reserve");
        if (AuditGrid.SelectedItem is not DisplayRow row) { DetailsText.Text = "Select a row in the journal."; return; }
        var entry = row.Item;
        var p = entry.Proposal;
        var d = entry.Decision;
        DetailsText.Text = $"{row.OutcomeText}: {row.ReasonText}\nOrder: {p.RequestId}  |  {p.Symbol} {p.Side}\n" +
            $"Quantity: {Format(p.Quantity)}  |  Entry: {Format(p.Entry)}  |  Stop: {Format(p.Stop)}\n" +
            $"Notional: {Format(d.Notional)}  |  Modeled risk: {Format(d.StopDistanceRisk)}\n" +
            (d.EffectiveQuantity.HasValue ? $"Size after checks: {Format(d.EffectiveQuantity)}{(d.QuantityAdjusted == true ? " (reduced)" : "")}\n" : "") +
            (d.PortfolioRisk.HasValue ? $"Portfolio risk: {Format(d.PortfolioRisk)}  |  Daily P&L: {Format(d.DayPnl)}\n" : "") +
            (d.MaxRiskPerTradePercent.HasValue
                ? $"Risk: {Format(d.RiskPercentOfEquity)}%  |  Limit: {Format(d.MaxRiskPerTradePercent)}% ({Format(d.PerTradeBudget)})\n" : "") +
            $"Logged: {entry.LoggedAtUtc.ToLocalTime():dd.MM.yyyy HH:mm:ss}  |  Policy: {d.PolicyVersion}\n" +
            $"Simulator receipt: {entry.ExchangeReceipt?.SubmissionId ?? "Not submitted"}";
    }

    private static string OperatorPath() => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"..","..","data","operator.key"));
    private async Task<Submission> SendOrderAsync(object request, bool privileged)
    {
        using var msg = new HttpRequestMessage(HttpMethod.Post, "v1/orders") { Content = JsonContent.Create(request) };
        if (privileged)
        {
            var key = (await File.ReadAllTextAsync(OperatorPath(),lifetime.Token)).Trim();
            if (key.Length != 64 || !key.All(Uri.IsHexDigit)) throw new InvalidDataException("Invalid operator key.");
            msg.Headers.Add("X-RiskGate-Operator",key);
        }
        using var res = await Api.SendAsync(msg,lifetime.Token);
        res.EnsureSuccessStatusCode();
        var result = await res.Content.ReadFromJsonAsync<Submission>(cancellationToken:lifetime.Token) ?? throw new InvalidDataException();
        if (result.Decision.Mode != "replay") throw new InvalidDataException();
        return result;
    }
    private async void Approve_Click(object sender, RoutedEventArgs e)
    {
        if (!available || sending || AuditGrid.SelectedItem is not DisplayRow row || row.Item.Decision.Reason!="approval_required") return;
        var p=row.Item.Proposal;
        if (p.Action is not (null or "open" or "reserve") || p.SignalAtUtc is null)
            return;
        if (!GateWindow.Confirm(this,$"Approve in simulation only?\n{p.Symbol} {p.Side}, quantity {Format(p.Quantity)}, entry {Format(p.Entry)}, stop {Format(p.Stop)}. The original signal must still be fresh.",
            "Approve entry")) return;
        sending=true; Controls(); ApproveButton.IsEnabled=false;
        try
        {
            var d=(await SendOrderAsync(p with { RequestId="op-"+Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(p.RequestId)).AsSpan(0,16)) },true)).Decision;
            Report($"{Outcome(d.Outcome)}: {Reason(d.Reason)}.",d.Outcome=="pass"?"Mint":"Rose");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or OperationCanceledException or JsonException or InvalidDataException)
        { if (!lifetime.IsCancellationRequested) Report("Approval failed. Check the local key and journal.","Rose"); }
        finally { sending=false; await RefreshAsync(); Controls(); }
    }
    private void Positions_Click(object sender, RoutedEventArgs e)
    {
        if (latest is null) { Report("Connector unavailable.","Rose"); return; }
        var window = new PositionsWindow(Api,SendOrderAsync) { Owner=this };
        window.ShowDialog();
        _ = RefreshAsync();
    }
    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (starting || !canStart) return;
        starting = true;
        Controls();
        Report("Starting local connector…");
        try
        {
            var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", ".."));
            var script = Path.Combine(root, "Start-DexterRiskGate.ps1");
            if (!File.Exists(script)) throw new FileNotFoundException();
            var info = new ProcessStartInfo("pwsh.exe") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = root };
            foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-File", script }) info.ArgumentList.Add(arg);
            using var process = Process.Start(info);
            for (var i = 0; i < 10 && !available; i++)
            {
                await Task.Delay(500, lifetime.Token);
                await RefreshAsync();
            }
            Report(available ? "Connector started." : "Could not start the connector. Check the Logs folder.", available ? "Mint" : "Rose");
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Report("Could not start the connector. Run Start-DexterRiskGate.ps1 from the project folder.", "Rose");
        }
        finally { starting = false; Controls(); }
    }

    private static string Format(decimal? n) => n?.ToString("0.############", CultureInfo.InvariantCulture) ?? "—";
    internal static string Outcome(string code) => code == "pass" ? "Passed" : "Blocked";
    internal static string Reason(string code) => code switch
    {
        "operator_paused" => "Operator paused entries",
        "entries_paused" => "New entries paused",
        "entries_resumed" => "Manual pause cleared; other rules still apply",
        "portfolio_flattened" => "Positions closed, orders canceled, entries paused",
        "checks_passed" => "Checks passed",
        "liquidity_removed" => "Liquidity wall removed",
        "stale_snapshot" => "Snapshot is stale",
        "future_snapshot" => "Snapshot is future-dated",
        "liquidity_unknown" => "Liquidity wall not confirmed",
        "snapshot_not_found" => "Snapshot not found",
        "invalid_proposal" => "Invalid order",
        "symbol_mismatch" => "Symbol mismatch",
        "invalid_stop" => "Stop is on the wrong side",
        "notional_limit" => "Notional limit exceeded",
        "risk_limit" => "Cash risk limit exceeded",
        "risk_per_trade_limit" => "Per-trade risk percentage exceeded",
        "precision_underflow" => "Value below minimum precision",
        "policy_unavailable" => "Risk settings unavailable",
        "approval_required" => "Operator approval required",
        "action_not_allowed" => "Agent action not allowed",
        "symbol_not_allowed" => "Symbol not allowed",
        "stale_signal" => "Signal is stale or missing its timestamp",
        "stop_required" => "Stop is required",
        "stop_distance_limit" => "Stop distance outside limits",
        "wider_stop_not_allowed" => "Widening the stop is not allowed",
        "leverage_limit" => "Leverage limit exceeded",
        "position_count_limit" => "Position and order count exceeded",
        "symbol_position_limit" => "Symbol limit exceeded",
        "margin_limit" => "Insufficient simulated margin",
        "aggregate_risk_limit" => "Aggregate risk limit exceeded",
        "daily_loss_limit" => "Daily loss limit reached",
        "entry_locked" => "New entries blocked until the next trading day",
        "target_not_found" => "Position or pending order not found",
        "target_kind_invalid" => "Action does not apply to this order type",
        "exit_not_allowed" => "Exit action blocked by policy",
        "invalid_reduce_quantity" => "Invalid reduction quantity",
        "pending_price_not_reached" => "Pending order price not reached",
        "mark_missing" => "No fresh replay price",
        _ => code
    };
}

public sealed record Dashboard(string Mode, string PolicyVersion, bool JournalAvailable, bool PolicyAvailable, int Total, int Passed, int Rejected, JournalItem[] Recent, HoldingView[]? Holdings = null, decimal? ReservedRisk = null, RiskOverview? Risk = null);
public sealed record JournalItem(DateTimeOffset LoggedAtUtc, Proposal Proposal, Decision Decision, Receipt? ExchangeReceipt);
public sealed record Proposal(string RequestId, string? SnapshotId, string? Symbol, string? Side, decimal Quantity, decimal Entry, decimal Stop,
    string? Action = null, string? TargetId = null, DateTimeOffset? SignalAtUtc = null, decimal? Leverage = null);
public sealed record Decision(string Mode, string Outcome, string Reason, string PolicyVersion, decimal? Notional, decimal? StopDistanceRisk,
    decimal? RiskPercentOfEquity = null, decimal? MaxRiskPerTradePercent = null, decimal? PerTradeBudget = null, decimal? EffectiveQuantity = null, bool? QuantityAdjusted = null,
    decimal? PortfolioRisk = null, decimal? DayPnl = null, RiskCheckView[]? Checks = null);
public sealed record Receipt(string SubmissionId);
public sealed record Submission(Decision Decision);
public sealed record DisplayRow(JournalItem Item)
{
    public string TimeText => Item.LoggedAtUtc.ToLocalTime().ToString("HH:mm:ss");
    public string Symbol => Item.Proposal.Symbol ?? "—";
    public string Snapshot => Item.Proposal.SnapshotId ?? "—";
    public string OutcomeText => MainWindow.Outcome(Item.Decision.Outcome);
    public string ReasonText => MainWindow.Reason(Item.Decision.Reason);
}

