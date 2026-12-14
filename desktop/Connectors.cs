using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DexterRiskGate.Desktop;

public partial class MainWindow
{
    private ConnectorsWindow? connectors;
    private async Task ShowAgentDecision(string requestId)
    {
        try
        {
            while(fetching) await Task.Delay(60,lifetime.Token);
            await RefreshAsync();
        }
        catch(OperationCanceledException) when(lifetime.IsCancellationRequested) {return;}
        if (lifetime.IsCancellationRequested) return;
        FilterBox.SelectedIndex = 0;
        if (AuditGrid.Items.OfType<DisplayRow>().FirstOrDefault(r=>r.Item.Proposal.RequestId==requestId) is { } row)
        {
            AuditGrid.SelectedItem=row;
            AuditGrid.ScrollIntoView(row);
            Activate();
        }
    }

    private void Connectors_Click(object sender,RoutedEventArgs e)
    {
        if(connectors is {IsVisible:true}) {connectors.Activate();return;}
        connectors=new ConnectorsWindow(ShowAgentDecision){Owner=this};
        connectors.Closed+=(_,_)=>connectors=null;
        connectors.Show();
    }
}

internal sealed record ReplayCase(string Id,string Symbol,DateTimeOffset ObservedAtUtc,bool? LiquidityIntact,decimal? Mark);
internal sealed record ReplayCatalog(string Mode,DateTimeOffset AsOfUtc,string Sha256,ReplayCase[] Snapshots);
internal sealed record ReplayHealth(string Mode,bool PolicyAvailable);
internal sealed record AgentResult(string RequestId,Decision Decision,Receipt? ExchangeReceipt);
internal sealed class ReplaySession
{
    private static readonly HttpClient Api=new(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false})
    {
        BaseAddress=new Uri("http://127.0.0.1:5077/"),Timeout=TimeSpan.FromSeconds(4)
    };
    public ReplayCatalog? Catalog {get;private set;}
    public ReplayCase? Current {get;private set;}
    public event Action? Changed;
    public async Task Load(CancellationToken ct)
    {
        var data=await Api.GetFromJsonAsync<ReplayCatalog>("v1/replay",ct);
        if(data is null || data.Mode!="replay" || data.Snapshots is not { Length:>0 })
            throw new InvalidDataException("Replay unavailable.");
        Catalog=data;
        Current=data.Snapshots.FirstOrDefault(s=>s.Id==(Current?.Id??"fresh"))??data.Snapshots[0];
        Changed?.Invoke();
    }
    public async Task<MarketData> ReadMarket(string id,CancellationToken ct)
    {
        var d=await Api.GetFromJsonAsync<MarketData>("v1/replay/market/"+Uri.EscapeDataString(id),ct);
        if(d is not {Mode:"replay",Synthetic:true} || d.SnapshotId!=id)throw new InvalidDataException("Invalid market replay.");
        return d;
    }
    public bool Select(string id)
    {
        if(Catalog?.Snapshots.FirstOrDefault(s=>s.Id==id) is not { } row)return false;
        Current=row;Changed?.Invoke();return true;
    }
    public async Task<AgentResult> Propose(Proposal proposal,CancellationToken ct)
    {
        var health=await Api.GetFromJsonAsync<ReplayHealth>("health",ct);
        if(health is not {Mode:"replay",PolicyAvailable:true}) throw new InvalidDataException("Replay mode or risk policy unavailable.");
        using var res=await Api.PostAsJsonAsync("v1/orders",proposal,ct); // Never adds operator credentials.
        res.EnsureSuccessStatusCode();
        var result=await res.Content.ReadFromJsonAsync<AgentResult>(cancellationToken:ct);
        if(result is null || result.RequestId!=proposal.RequestId || result.Decision.Mode!="replay")
            throw new InvalidDataException("Unexpected replay response.");
        return result;
    }
}

internal static class SimStyle
{
    internal static readonly CultureInfo Ru=CultureInfo.GetCultureInfo("ru-RU");
    internal static readonly CultureInfo En=CultureInfo.GetCultureInfo("en-US");
    internal static string F(decimal? n)=>n?.ToString("0.########",En)??"—";
    internal static bool IsIo(Exception e)=>e is HttpRequestException or OperationCanceledException or JsonException or IOException or InvalidDataException or NotSupportedException;
    internal static void Setup(Window w,string title,double width,double height)
    {
        w.Title=BuildInfo.WithVersion(title);w.Width=width;w.Height=height;w.MinWidth=width-70;w.MinHeight=Math.Min(height,440);
        w.FontFamily=new FontFamily("Segoe UI");w.FontSize=14;
        w.WindowStartupLocation=WindowStartupLocation.CenterOwner;
    }
    internal static TextBlock Label(string text, double size=14,Brush? brush=null) =>
        new(){Text=text,FontSize=size,Foreground=brush??UiTheme.ForWindow(nameof(ConnectorsWindow)).Brush("Ink"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,7)};
    internal static Border Card(UIElement child, Brush surface) => new(){Child=child,Background=surface,Padding=new Thickness(13),CornerRadius=new CornerRadius(8),Margin=new Thickness(0,0,0,10)};
    internal static Button Button(string text) => new(){Content=text,Padding=new Thickness(10,6,10,6),Margin=new Thickness(0,0,8,7),HorizontalContentAlignment=HorizontalAlignment.Center};

}

internal sealed class ConnectorsWindow:GateWindow
{
    private readonly ReplaySession session=new();
    private readonly CancellationTokenSource life=new();
    private Window? agent,market;
    private static UiTheme Palette => UiTheme.ForWindow(nameof(ConnectorsWindow));
    private readonly TextBlock status=SimStyle.Label("Checking local RiskGate…",13,Palette.Brush("Subtle"));
    public ConnectorsWindow(Func<string,Task> selected)
    {
        UseTheme(Palette);
        SimStyle.Setup(this,"Connectors | Dexter RiskGate",650,455);
        var body=new StackPanel{Margin=new Thickness(18)};
        Content=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        body.Children.Add(SimStyle.Label("Choose an agent and market source. This build executes only in replay.",14,Palette.Brush("Subtle")));
        var a=new StackPanel();
        a.Children.Add(SimStyle.Label("Agent",16,Palette.Brush("Accent")));
        var ac=new ComboBox{Margin=new Thickness(0,0,0,7)};
        ac.Items.Add(new ComboBoxItem{Content="HermesTraderAgent / simulation"});
        ac.Items.Add(new ComboBoxItem{Content="Hermes Desktop / real agent · not connected",IsEnabled=false});
        ac.SelectedIndex=0;a.Children.Add(ac);
        var openAgent=SimStyle.Button("Open agent simulator");a.Children.Add(openAgent);
        openAgent.Click+=(_,_)=>ShowAgent(selected);
        body.Children.Add(SimStyle.Card(a,Palette.Brush("Surface")));
        var m=new StackPanel();
        m.Children.Add(SimStyle.Label("Market",16,Palette.Brush("Accent")));
        var mc=new ComboBox{Margin=new Thickness(0,0,0,7)};
        mc.Items.Add(new ComboBoxItem{Content="Local market simulator / replay"});
        mc.Items.Add(new ComboBoxItem{Content="Binance Demo API · not connected",IsEnabled=false});
        mc.SelectedIndex=0;m.Children.Add(mc);
        var openMarket=SimStyle.Button("Open market simulator");m.Children.Add(openMarket);
        openMarket.Click+=(_,_)=>ShowMarket();
        body.Children.Add(SimStyle.Card(m,Palette.Brush("Surface")));body.Children.Add(status);
        var check=SimStyle.Button("Check connection");body.Children.Add(check);
        check.Click+=async (_,_)=>await Reload();
        Loaded+=async (_,_)=>await Reload();Closed+=(_,_)=>life.Cancel();
        session.Changed+=()=>ShowStatus();
    }
    private void ShowStatus()=>status.Text=$"127.0.0.1:5077 · replay · active snapshot: {session.Current?.Id??"—"}";
    private async Task Reload()
    {
        try {await session.Load(life.Token);}
        catch(Exception e) when(SimStyle.IsIo(e)) {if(!life.IsCancellationRequested)status.Text="Replay unavailable. Check that the local connector is running.";}
    }
    private void ShowAgent(Func<string,Task> selected)
    {
        if(agent is {IsVisible:true}){agent.Activate();return;}
        agent=new HermesSimulatorWindow(session,selected){Owner=this};agent.Closed+=(_,_)=>agent=null;agent.Show();
    }
    private void ShowMarket()
    {
        if(market is {IsVisible:true}){market.Activate();return;}
        market=new MarketSimulatorWindow(session){Owner=this};market.Closed+=(_,_)=>market=null;market.Show();
    }
}

