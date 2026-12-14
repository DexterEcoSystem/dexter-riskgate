using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace DexterRiskGate.Desktop;

public sealed record RiskOverview(bool EntriesPaused,bool PolicyLock,bool DailyLossReached,decimal? DailyPnl,
    decimal? DailyLossLimit,string? DayStartUtc,bool? CountUnrealized,bool? ApprovalRequired,bool? AdvancedEnabled,decimal? MaxTotalRisk,
    BookStateView[]? Books,decimal PositionRisk,decimal PendingRisk);
public sealed record BookStateView(string Symbol,decimal? AgeSeconds,int? LimitSeconds,bool Fresh);
public sealed record RiskCheckView(string Rule,decimal? Actual,decimal? Limit,bool Passed,decimal? Minimum);
public sealed record RiskCheckRow(string Rule,string Actual,string Limit,string Result);

public partial class MainWindow
{
    private bool controlsOnline;
    private void ControlButtons()
    {
        PauseButton.IsEnabled=FlattenButton.IsEnabled=controlsOnline && !sending && !starting && latest?.Risk is not null;
        PauseButton.Content=latest?.Risk?.EntriesPaused==true?"Resume new entries":"Pause new entries";
    }
    private void RenderRisk(Dashboard? data)
    {
        var r=data?.Risk;
        EntryMode.Text=r is null?"No current data":r.EntriesPaused?"Manually paused":r.PolicyLock?"Blocked by policy":
            r.DailyLossReached?"Daily limit reached":r.AdvancedEnabled==false?"Advanced rules disabled":
            r.ApprovalRequired==true?"Approval required":"Policy controlled";
        EntryMode.Foreground=Brush(r is null?"Muted":r.EntriesPaused||r.PolicyLock||r.DailyLossReached?"Rose":"Mint");
        EntryModeHint.Text=r?.EntriesPaused==true?"New entries and pending fills blocked":"Simulation only";
        UsedRisk.Text=r is null?"No data":$"{Format(data!.ReservedRisk)} / {Cap(r.MaxTotalRisk)}";
        UsedRiskHint.Text=r is null?"":$"Positions: {Format(r.PositionRisk)} · orders: {Format(r.PendingRisk)}";
        DayPnl.Text=r?.DailyPnl is decimal p?$"{Format(p)} / {Cap(r.DailyLossLimit)}":"No data";
        DayPnlHint.Text=r?.DayStartUtc is null?"":$"{(r.CountUnrealized==true?"Realized + unrealized":"Realized")} · {r.DayStartUtc} UTC";
        var books=r?.Books ?? [];
        var sample=books.OrderBy(b=>b.Fresh).ThenByDescending(b=>b.AgeSeconds).FirstOrDefault();
        BookState.Text=sample is null?"No data":$"{sample.Symbol}: {Format(sample.AgeSeconds)} / {Format(sample.LimitSeconds)} s";
        BookStateHint.Text=sample is null?"No live Binance feed":sample.Fresh?"Replay snapshot is fresh":"No fresh snapshot";
        BookState.Foreground=Brush(sample is null?"Muted":sample.Fresh?"Mint":"Rose");
        BookState.ToolTip=books.Length==0?null:string.Join(Environment.NewLine,books.Select(b=>$"{b.Symbol}: {Format(b.AgeSeconds)} / {Format(b.LimitSeconds)} s"));
    }
    private static string Cap(decimal? n)=>n.HasValue?Format(n):"not set";
    private static string CheckValue(string key,decimal? v)=> key switch
    {
        "liquidity" => v switch {1m=>"Confirmed",0m=>"Removed",_=>"Unknown"},
        "signal_age" or "snapshot_age" => v.HasValue?$"{Format(v)} s":"No data",
        "stop_distance" => v.HasValue?$"{Format(v)} %":"No data",
        _=>Format(v)
    };
    private static string CheckTitle(string key)=>key switch
    {
        "snapshot_age"=>"Snapshot age","signal_age"=>"Signal age","liquidity"=>"Snapshot liquidity wall",
        "stop_distance"=>"Stop distance","position_count_limit"=>"Positions and pending orders","leverage_limit"=>"Leverage",
        "notional_limit"=>"Order notional","risk_limit"=>"Trade risk","risk_per_trade_limit"=>"Cash risk budget",
        "aggregate_risk_limit"=>"Aggregate risk","daily_loss_limit"=>"Daily loss","symbol_position_limit"=>"Symbol notional",
        "margin_limit"=>"Margin",_=>Reason(key)
    };
    private void RenderChecks(JournalItem? item)
    {
        if(item is null) { ChecksGrid.ItemsSource=null;return; }
        var d=item.Decision;
        var action=d.Reason switch
        {
            "approval_required"=>"Awaiting operator","entries_paused"=>"Entries paused",
            "entries_resumed"=>"Manual pause cleared","portfolio_flattened"=>"Closed in simulation",
            _ when d.QuantityAdjusted==true=>"Size reduced",
            _ when item.ExchangeReceipt is not null=>"Accepted by simulator",
            _=>"Rejected"
        };
        var rows=new List<RiskCheckRow>{new("Summary",Reason(d.Reason),"—",action)};
        rows.AddRange((d.Checks ?? []).Select(c=>new RiskCheckRow(CheckTitle(c.Rule),CheckValue(c.Rule,c.Actual),
            c.Minimum.HasValue?$"{CheckValue(c.Rule,c.Minimum)} … {CheckValue(c.Rule,c.Limit)}":CheckValue(c.Rule,c.Limit),
            c.Passed?"Passed":d.QuantityAdjusted==true?"Exceeded before resize":"Failed")));
        if(d.Checks is null && !IsControl(item.Proposal.Action))
            rows.Add(new("Details","Not recorded","—","—"));
        ChecksGrid.ItemsSource=rows;
    }
    private static bool IsControl(string? action)=>action is "pause-entries" or "resume-entries" or "flatten-portfolio";
    private async void Pause_Click(object sender,RoutedEventArgs e)
    {
        if(latest?.Risk is { } r) await RunControl(r.EntriesPaused?"resume-entries":"pause-entries");
    }
    private async void Flatten_Click(object sender,RoutedEventArgs e)
    {
        if(!controlsOnline||sending)return;
        if(GateWindow.Confirm(this,"Simulation only: close positions at fresh replay prices, cancel pending orders, and pause new entries?",
            "Close all positions"))
            await RunControl("flatten-portfolio");
    }
    private async Task RunControl(string action)
    {
        if(!controlsOnline||sending)return;
        sending=true;Controls();
        try
        {
            var result=await SendOrderAsync(new {requestId="control-"+Guid.NewGuid().ToString("N"),action},true);
            Report(Reason(result.Decision.Reason),result.Decision.Outcome=="pass"?"Mint":"Rose");
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or HttpRequestException or OperationCanceledException or JsonException)
        {
            if(!lifetime.IsCancellationRequested) Report("No confirmation received. Check the mode and journal before retrying.","Rose");
        }
        finally {sending=false;await RefreshAsync();Controls();}
    }
}
