using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DexterRiskGate.Desktop;

internal sealed record MarketCandle(DateTimeOffset Time,decimal Open,decimal High,decimal Low,decimal Close,decimal Volume);
internal sealed record DepthPoint(decimal Price,decimal Size,decimal Total,bool Wall);
internal sealed record TradePoint(DateTimeOffset Time,decimal Price,decimal Size,string Side);
internal sealed record MarketData(string Mode,bool Synthetic,string SnapshotId,string Symbol,string Quote,int PriceDecimals,
    DateTimeOffset ObservedAtUtc,DateTimeOffset AsOfUtc,bool? LiquidityIntact,decimal AgeSeconds,
    decimal Last,decimal Mark,decimal Index,decimal FundingPercent,decimal Change24hPercent,decimal High24h,decimal Low24h,
    decimal BaseVolume24h,decimal QuoteVolume24h,decimal OpenInterest,decimal Spread,decimal SpreadBps,
    MarketCandle[] Candles,DepthPoint[] Asks,DepthPoint[] Bids,TradePoint[] Trades);

public partial class MarketSimulatorWindow:GateWindow
{
    private static readonly Brush Green=UiTheme.Market.Brush("Success"),Red=UiTheme.Market.Brush("Danger"),Yellow=UiTheme.Market.Brush("Gold"),
        Gray=UiTheme.Market.Brush("Subtle"),White=UiTheme.Market.Brush("Ink"),Active=UiTheme.Market.Brush("GoldSurface"),
        Normal=UiTheme.Market.Brush("Button"), BidFill=UiTheme.Market.Brush("BidSurface"),AskFill=UiTheme.Market.Brush("AskSurface");
    private readonly ReplaySession replay;
    private readonly CancellationTokenSource life=new();
    private CancellationTokenSource? reading;
    private string? loadedHash;
    private bool filling;
    private int length=96;
    private MarketData? data;
    private sealed record MarketChoice(string Symbol)
    { public override string ToString()=>Symbol+"  Perp"; }
    private sealed record CaseChoice(ReplayCase Case)
    {
        public override string ToString() => Case.Id switch
        {
            "fresh" => "fresh",
            _ when Case.Id.StartsWith(Case.Symbol+"-",StringComparison.OrdinalIgnoreCase) => Case.Id[(Case.Symbol.Length+1)..],
            _ => Case.Id
        };
    }
    internal MarketSimulatorWindow(ReplaySession replay)
    {
        InitializeComponent();UseTheme(UiTheme.Market);Title=BuildInfo.WithVersion(Title);this.replay=replay;
        replay.Changed+=OnReplay;
        Loaded+=async (_,_)=>await Reload();
        Closed+=(_,_)=>{replay.Changed-=OnReplay;life.Cancel();reading?.Cancel();};
        SetRange();
    }

    private void OnReplay()
    {
        if(life.IsCancellationRequested)return;
        ActiveText.Text="Active Hermes snapshot: "+(replay.Current is { } a?$"{a.Symbol} · {a.Id}":"—");
        if(replay.Catalog is not { } catalog||loadedHash==catalog.Sha256)return;
        loadedHash=catalog.Sha256;
        var symbols=catalog.Snapshots.Select(s=>s.Symbol).Distinct().Take(10).ToArray();
        filling=true;
        Markets.ItemsSource=symbols.Select(s=>new MarketChoice(s)).ToArray();
        Markets.SelectedItem=Markets.Items.OfType<MarketChoice>().FirstOrDefault(s=>s.Symbol==replay.Current?.Symbol)??Markets.Items[0];
        TickerBar.Children.Clear();
        foreach(var m in Markets.Items.OfType<MarketChoice>())
        {
            var b=new Button{Content=m.Symbol,Padding=new Thickness(10,4,10,4),Tag=m};
            b.Click+=(_,_)=>Markets.SelectedItem=m;TickerBar.Children.Add(b);
        }
        filling=false;
        SetCases(replay.Current?.Id);
    }
    private void SetCases(string? prefer=null)
    {
        if(Markets.SelectedItem is not MarketChoice m||replay.Catalog is not { } catalog)return;
        filling=true;
        var rows=catalog.Snapshots.Where(s=>s.Symbol==m.Symbol).Select(s=>new CaseChoice(s)).ToArray();
        Cases.ItemsSource=rows;
        Cases.SelectedItem=rows.FirstOrDefault(r=>r.Case.Id==prefer)
            ?? rows.FirstOrDefault(r=>r.Case.Id.EndsWith("fresh"))??rows.FirstOrDefault();
        foreach(var item in TickerBar.Children.OfType<Button>())item.Background=Equals(item.Tag,m)?Active:Normal;
        filling=false;
        _=Preview();
    }
    private void Market_Changed(object sender,SelectionChangedEventArgs e){if(!filling)SetCases();}
    private void Case_Changed(object sender,SelectionChangedEventArgs e){if(!filling)_=Preview();}
    private void Apply_Click(object sender,RoutedEventArgs e)
    {
        if(data is not null && Cases.SelectedItem is CaseChoice c && data.SnapshotId==c.Case.Id && replay.Select(c.Case.Id))
            StatusText.Text=$"{c.Case.Symbol}: Snapshot shared with Hermes. No order sent.";
    }
    private async void Reload_Click(object sender,RoutedEventArgs e)=>await Reload();
    private async Task Reload()
    {
        try
        {
            var prior=loadedHash;
            await replay.Load(life.Token);
            if(prior is not null && prior==loadedHash)await Preview();
        }
        catch(Exception e) when(SimStyle.IsIo(e))
        {
            if(!life.IsCancellationRequested)Clear("Replay unavailable. Check the local connector.");
        }
    }
    private async Task Preview()
    {
        if(Cases.SelectedItem is not CaseChoice row||life.IsCancellationRequested)return;
        reading?.Cancel();
        var job=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
        reading=job;
        Clear("Loading "+row.Case.Symbol+"…");
        try
        {
            var market=await replay.ReadMarket(row.Case.Id,job.Token);
            if(job.IsCancellationRequested || reading!=job)return;
            if(market.Symbol!=row.Case.Symbol||market.Mark!=row.Case.Mark||market.Candles is not {Length:>0}||
                market.Asks is not {Length:>0}||market.Bids is not {Length:>0}||market.Trades is null)
            {Clear("Market snapshot does not match the replay catalog.");return;}
            data=market;Render(market);ApplyButton.IsEnabled=true;
        }
        catch(Exception e) when(SimStyle.IsIo(e))
        {
            if(!job.IsCancellationRequested&&reading==job)Clear("No data for this snapshot. Check the local connector.");
        }
        finally {if(reading==job)reading=null;job.Dispose();}
    }
    private void Clear(string status)
    {
        data=null;ApplyButton.IsEnabled=false;StatusText.Text=status;LastText.Text="—";ChartInfo.Text="OHLC and volume · replay";
        SpreadText.Text="Spread —";Chart.SetData(null,length);
        MetricBar.Children.Clear();DepthRows.Children.Clear();TradeRows.Children.Clear();
    }
    private void MarketMetric(string label,string value,Brush? ink=null)
    {
        var s=new StackPanel{Margin=new Thickness(0,0,14,4)};
        s.Children.Add(new TextBlock{Text=label,Foreground=Gray,FontSize=11});
        s.Children.Add(new TextBlock{Text=value,Foreground=ink??White,FontSize=13,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,4,0,0)});
        MetricBar.Children.Add(s);
    }
    private static string Price(decimal n,MarketData m)=>n.ToString($"N{Math.Clamp(m.PriceDecimals,0,8)}",SimStyle.En);
    private static string Short(decimal n)=>n>=1_000_000_000m?$"{n/1_000_000_000m:0.##}B":n>=1_000_000m?$"{n/1_000_000m:0.##}M":n>=1000m?$"{n/1000m:0.##}K":SimStyle.F(n);
    private static string Pct(decimal n)=>n.ToString("+0.00;-0.00;0.00",SimStyle.En)+" %";
    private void AddRow(Panel parent,string a,string b,string c,Brush ink,Brush? back=null,bool strong=false)
    {
        var row=new System.Windows.Controls.Primitives.UniformGrid{Columns=3,Background=back,Margin=new Thickness(0,1,0,0)};
        row.Children.Add(new TextBlock{Text=a,Foreground=ink,FontSize=12,FontWeight=strong?FontWeights.Bold:FontWeights.Normal,Padding=new Thickness(3,0,0,0)});
        row.Children.Add(new TextBlock{Text=b,Foreground=White,FontSize=12,TextAlignment=TextAlignment.Right});
        row.Children.Add(new TextBlock{Text=c,Foreground=Gray,FontSize=12,TextAlignment=TextAlignment.Right,Padding=new Thickness(0,0,4,0)});
        parent.Children.Add(row);
    }
    private void Render(MarketData m)
    {
        LastText.Text=Price(m.Last,m);LastText.Foreground=m.Change24hPercent>=0?Green:Red;
        var asset=m.Symbol[..^m.Quote.Length];
        MarketMetric("24h Δ",Pct(m.Change24hPercent),m.Change24hPercent>=0?Green:Red);
        MarketMetric("Mark",Price(m.Mark,m));MarketMetric("Index",Price(m.Index,m));
        MarketMetric("Funding / 8h",m.FundingPercent.ToString("0.00000",SimStyle.En)+" %");
        MarketMetric("24h High / Low",$"{Price(m.High24h,m)} / {Price(m.Low24h,m)}");
        MarketMetric($"24h Vol ({m.Quote})",Short(m.QuoteVolume24h));
        MarketMetric($"Open Interest ({m.Quote})",Short(m.OpenInterest));
        var last=m.Candles[^1];
        ChartInfo.Text=$"{m.Symbol} Perp   O {Price(last.Open,m)}   H {Price(last.High,m)}   L {Price(last.Low,m)}   C {Price(last.Close,m)}   ·   Volume {Short(last.Volume)} {asset}";
        SpreadText.Text=$"Spread {Price(m.Spread,m)} {m.Quote} ({m.SpreadBps:0.##} bps) · size in {asset}";
        foreach(var row in m.Asks.Take(5).Reverse())AddRow(DepthRows,Price(row.Price,m),Short(row.Size),Short(row.Total),Red,AskFill);
        AddRow(DepthRows,Price(m.Last,m),m.Quote,"mark "+Price(m.Mark,m),Yellow,null,true);
        foreach(var row in m.Bids.Take(5))AddRow(DepthRows,(row.Wall?"◆ ":"")+Price(row.Price,m),Short(row.Size),Short(row.Total),row.Wall?Yellow:Green,BidFill,row.Wall);
        foreach(var t in m.Trades.Take(8))AddRow(TradeRows,Price(t.Price,m),Short(t.Size),t.Time.UtcDateTime.ToString("HH:mm:ss",CultureInfo.InvariantCulture),t.Side=="buy"?Green:Red);
        var wall=m.LiquidityIntact switch {true=>"confirmed",false=>"removed",_=>"unknown"};
        StatusText.Text=$"{m.SnapshotId} · {m.ObservedAtUtc.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC · age {SimStyle.F(m.AgeSeconds)} s · liquidity wall {wall}"+(m.AgeSeconds<0?" · future-dated snapshot":"");
        SetRange();
    }
    private void Range_Click(object sender,RoutedEventArgs e)
    {if(sender is Button {Tag:string tag}&&int.TryParse(tag,out var r)){length=r;SetRange();}}
    private void SetRange()
    {
        foreach(var b in new[]{ChartDay,ChartTwo,ChartAll})b.Background=Equals(b.Tag,length.ToString())?Active:Normal;
        Chart.SetData(data,length);
    }
}
