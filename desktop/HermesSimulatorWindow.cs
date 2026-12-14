using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Text.RegularExpressions;

namespace DexterRiskGate.Desktop;

public partial class HermesSimulatorWindow:GateWindow
{
    private sealed record Message(string Role,string Body,DateTime At);
    private sealed class ChatSession(int id)
    {
        public string Title {get;}=$"Session {id}";
        public List<Message> Messages {get;}=[];
        public string? LastRequestId {get;set;}
    }
    private readonly ReplaySession replay;
    private readonly Func<string,Task> selected;
    private readonly CancellationTokenSource life=new();
    private bool busy;
    private int sessionNumber;
    private ChatSession? active;
    private static readonly Brush Ink=UiTheme.Hermes.Brush("Ink"), Muted=UiTheme.Hermes.Brush("Subtle"), Accent=UiTheme.Hermes.Brush("Accent");
    internal HermesSimulatorWindow(ReplaySession replay,Func<string,Task> selected)
    {
        InitializeComponent();
        UseTheme(UiTheme.Hermes);
        Title=BuildInfo.WithVersion(Title);
        this.replay=replay;this.selected=selected;
        replay.Changed+=UpdateControls;
        Closed+=(_,_)=>{replay.Changed-=UpdateControls;life.Cancel();};
        Loaded+=async (_,_)=>{
            try { if(replay.Catalog is null)await replay.Load(life.Token); }
            catch(Exception e) when(SimStyle.IsIo(e)){ if(!life.IsCancellationRequested)StatusText.Text="RiskGate unavailable. Select Market to retry."; }
        };
        NewChat();
    }
    private void NewChat()
    {
        if(busy&&!life.IsCancellationRequested)return;
        if(Sessions.Items.Count>=24)
        {
            Add("HermesTraderAgent","This window already has 24 sessions. Use an existing session or reopen the simulator.");return;
        }
        var s=new ChatSession(++sessionNumber);
        Sessions.Items.Add(s);Sessions.SelectedItem=s;
        Add("HermesTraderAgent","I read market replay from Dexter RiskGate. Select Market or type /market BTCUSDT. For a manual test order, select + Order. Type /help for commands.");
        CommandBox.Focus();
    }
    private void New_Click(object sender,RoutedEventArgs e)=>NewChat();
    private void Session_Changed(object sender,SelectionChangedEventArgs e)
    {
        active=Sessions.SelectedItem as ChatSession;
        if(active is not { } current)return;
        SessionTitle.Text=current.Title;
        Chat.Children.Clear();
        foreach(var m in current.Messages)RenderMessage(m);
        ChatScroll.ScrollToEnd();UpdateControls();
    }
    private void RenderMessage(Message m)
    {
        var isUser=m.Role=="You";
        var lines=new StackPanel();
        var title=new TextBlock{Text=$"{m.Role}   {m.At:HH:mm}",FontSize=12,FontWeight=FontWeights.SemiBold,
            Foreground=isUser?Accent:Muted,Margin=new Thickness(0,0,0,5)};
        var text=new TextBlock{Text=m.Body,Foreground=Ink,TextWrapping=TextWrapping.Wrap,FontSize=14,LineHeight=21};
        var menu=new ContextMenu();
        var copy=new MenuItem{Header="Copy message"};
        copy.Click+=(_,_)=>{try{Clipboard.SetText(m.Body);}catch(System.Runtime.InteropServices.COMException){}};
        menu.Items.Add(copy);text.ContextMenu=menu;
        lines.Children.Add(title);lines.Children.Add(text);
        var card=new Border{Child=lines,Padding=new Thickness(13),Margin=new Thickness(isUser?28:0,0,0,11),CornerRadius=new CornerRadius(7),
            Background=UiTheme.Hermes.Brush(isUser?"Hover":"Surface"),BorderBrush=UiTheme.Hermes.Brush("Border"),BorderThickness=new Thickness(1)};
        Chat.Children.Add(card);
    }
    private void Add(string role,string body)
    {
        if(life.IsCancellationRequested||active is not { } current)return;
        var m=new Message(role,body,DateTime.Now);
        if(current.Messages.Count>=100){current.Messages.RemoveAt(0);Chat.Children.RemoveAt(0);}
        current.Messages.Add(m);RenderMessage(m);
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(()=>ChatScroll.ScrollToEnd()));
    }
    private void UpdateControls()
    {
        if(life.IsCancellationRequested)return;
        SendOrderButton.IsEnabled=!busy&&replay.Current is not null;
        AuditButton.IsEnabled=!busy&&active?.LastRequestId is not null;
        MarketButton.IsEnabled=SendChatButton.IsEnabled=CommandBox.IsEnabled=Sessions.IsEnabled=!busy;
        StatusText.Text=busy?"Processing request…":replay.Current is { } c?
            $"RiskGate · {c.Symbol} · {c.Id} · price {SimStyle.F(c.Mark)}":"RiskGate · no snapshot loaded";
    }
    private void ToggleOrder_Click(object sender,RoutedEventArgs e)
        => OrderPanel.Visibility=OrderPanel.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
    private async void Audit_Click(object sender,RoutedEventArgs e)
    { if(active?.LastRequestId is { } id)await selected(id); }
    private async void SendOrder_Click(object sender,RoutedEventArgs e)=>await SendOrder();
    private async void Market_Click(object sender,RoutedEventArgs e)=>await ReadMarket(null,false);
    private async void SendChat_Click(object sender,RoutedEventArgs e)=>await SendChat();
    private async void Command_KeyDown(object sender,KeyEventArgs e)
    {if(e.Key==Key.Enter){e.Handled=true;await SendChat();}}
    private async Task SendChat()
    {
        if(busy)return;
        var command=CommandBox.Text.Trim();
        if(command.Length==0)return;
        if(command.Length>300){Add("HermesTraderAgent","Command too long. Limit: 300 characters.");return;}
        CommandBox.Clear();Add("You",command);
        var cmd=command.ToLowerInvariant();
        if(cmd is "/help" or "help" or "помощь")
            Add("HermesTraderAgent","/market reads the active snapshot. /market BTCUSDT reads the latest snapshot for that symbol at replay time. /market stale reads a specific snapshot. /snapshots lists them. To submit a test order, select + Order or type /order. /fresh, /wall-removed, /stale and /future each submit one test order using that snapshot.");
        else if(cmd=="/snapshots"||cmd=="покажи снимки")await ReadMarket(null,true);
        else if(cmd is "/order" or "/заявка")OrderPanel.Visibility=Visibility.Visible;
        else if(cmd is "/fresh" or "/wall-removed" or "/stale" or "/future")
        {
            if(!replay.Select(cmd[1..])){Add("HermesTraderAgent","Snapshot unavailable. Read the market first.");return;}
            await SendOrder();
        }
        else if(cmd is "/market" or "/quote" || cmd.StartsWith("/market ") || cmd.StartsWith("/quote "))
        {
            var args=command.Split((char[]?)null,2,StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
            await ReadMarket(args.Length==2?args[1]:null,false);
        }
        else if(Regex.IsMatch(cmd,@"\b(рын\w*|котиров\w*|цен\w*|плотност\w*|market|quote|price|liquidity)\b"))
        {
            var symbol=Regex.Match(command,@"\b[A-Za-z0-9]{2,14}(?:USDT|USDC|USD)\b",RegexOptions.IgnoreCase).Value;
            await ReadMarket(symbol.Length==0?null:symbol,false);
        }
        else Add("HermesTraderAgent","You can read market data or submit manual test orders. Type /help or select Market.");
        if(!life.IsCancellationRequested)CommandBox.Focus();
    }
    private async Task ReadMarket(string? query,bool all)
    {
        if(busy)return;
        busy=true;UpdateControls();
        try
        {
            await replay.Load(life.Token); // GET /v1/replay only; never calls order submission.
            if(replay.Catalog is not { } catalog)return;
            var tag=$"Source: Dexter RiskGate replay. Replay clock: {catalog.AsOfUtc.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC.";
            if(all)
            {
                var lines=catalog.Snapshots.Take(40).Select(s=>$"{s.Id} · {s.Symbol} · price {SimStyle.F(s.Mark)} · liquidity wall {Density(s)}");
                var more=catalog.Snapshots.Length>40? $"{Environment.NewLine}Showing the first 40 snapshots.":"";
                Add("Market · RiskGate",tag+Environment.NewLine+string.Join(Environment.NewLine,lines)+more);return;
            }
            var found=query is null?replay.Current:
                catalog.Snapshots.FirstOrDefault(s=>string.Equals(s.Id,query,StringComparison.OrdinalIgnoreCase))??
                catalog.Snapshots.Where(s=>string.Equals(s.Symbol,query,StringComparison.OrdinalIgnoreCase)&&s.ObservedAtUtc<=catalog.AsOfUtc)
                    .MaxBy(s=>s.ObservedAtUtc);
            if(found is null){Add("Market · RiskGate",$"«{query}» was not found in this replay. Use /snapshots to see what is available.");return;}
            var age=(decimal)(catalog.AsOfUtc-found.ObservedAtUtc).TotalSeconds;
            var ageText=age<0?$"future-dated (+{SimStyle.F(-age)} s)":$"{SimStyle.F(age)} s";
            string stats="";
            try
            {
                var m=await replay.ReadMarket(found.Id,life.Token);
                if(m.Symbol==found.Symbol && m.Mark==found.Mark)
                    stats=$"{Environment.NewLine}Last: {SimStyle.F(m.Last)} {m.Quote} · spread: {SimStyle.F(m.Spread)} · 24h: {m.Change24hPercent:+0.00;-0.00;0.00}% · funding: {m.FundingPercent:0.00000}%";
            }
            catch(Exception e) when(SimStyle.IsIo(e)) { }
            Add("Market · RiskGate",
                $"{found.Symbol} · {found.Id}{Environment.NewLine}Mark price: {SimStyle.F(found.Mark)} · liquidity wall: {Density(found)}{stats}{Environment.NewLine}Time: {found.ObservedAtUtc.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC · age: {ageText}{Environment.NewLine}{tag}");
        }
        catch(Exception e) when(SimStyle.IsIo(e))
        { Add("Market · RiskGate","Could not read market data. Check the local Dexter RiskGate connector. No order was sent."); }
        finally{busy=false;UpdateControls();}
    }
    private static string Density(ReplayCase s)=>s.LiquidityIntact switch{true=>"confirmed",false=>"removed",_=>"unknown"};
    private static bool Parse(string text,out decimal value)
    {
        const NumberStyles style=NumberStyles.AllowDecimalPoint;
        return (decimal.TryParse(text.Trim(),style,SimStyle.Ru,out value)||decimal.TryParse(text.Trim(),style,CultureInfo.InvariantCulture,out value))
            && value is >=0.00000001m and <=1_000_000_000m;
    }
    private async Task SendOrder()
    {
        if(busy||active is not { } current)return;
        if(replay.Current is not { } snapshot){Add("HermesTraderAgent","No snapshot. Select Market first.");return;}
        if(!Parse(QuantityBox.Text,out var q)||!Parse(EntryBox.Text,out var price)||!Parse(StopBox.Text,out var stop))
        {Add("HermesTraderAgent","Enter positive numbers for quantity, entry price, and stop.");return;}
        var id="hermes-sim-"+Guid.NewGuid().ToString("N");
        var side=DirectionBox.SelectedIndex==1?"short":"long";
        var action=ActionBox.SelectedIndex==1?"reserve":"open";
        var p=new Proposal(id,snapshot.Id,snapshot.Symbol,side,q,price,stop,action,SignalAtUtc:DateTimeOffset.UtcNow);
        busy=true;UpdateControls();
        Add("HermesTraderAgent",$"Test order {action}: {snapshot.Symbol} {side}, size {SimStyle.F(q)}, entry {SimStyle.F(price)}, stop {SimStyle.F(stop)}, snapshot {snapshot.Id}.{Environment.NewLine}ID: {id}");
        try
        {
            var answer=await replay.Propose(p,life.Token);
            if(life.IsCancellationRequested)return;
            current.LastRequestId=id;
            var d=answer.Decision;
            var status=d.Reason=="approval_required"?"Awaiting manual approval":
                d.Outcome=="pass"?"Accepted in simulation":"Rejected";
            var note=d.Reason=="approval_required"?" Approve it in the RiskGate decision journal.":
                answer.ExchangeReceipt is { } receipt?$" Simulation receipt: {receipt.SubmissionId}.":"";
            Add("Dexter RiskGate",$"{status}: {MainWindow.Reason(d.Reason)} ({d.Reason}).{note}");
        }
        catch(Exception e) when(SimStyle.IsIo(e))
        { current.LastRequestId=id;Add("Dexter RiskGate",$"No response received. Check ID {id} in the journal before retrying."); }
        finally {busy=false;UpdateControls();}
    }
}
