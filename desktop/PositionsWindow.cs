using System.Globalization;
using System.Net.Http;
using System.Net.Http.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DexterRiskGate.Desktop;

public sealed record HoldingView(string Id, string Kind, string Symbol, string Side, decimal Quantity,
    decimal Entry, decimal Stop, decimal UnitRisk)
{
    public override string ToString() =>
        $"{(Kind=="pending"?"Pending":"Open")} · {Symbol} {Side} · {Quantity:G} · entry {Entry:G} · stop {Stop:G} · risk {Quantity*UnitRisk:G}";
}
internal sealed class PositionsWindow : GateWindow
{
    private readonly HttpClient api;
    private readonly Func<object,bool,Task<Submission>> submit;
    private readonly ListBox positions=new(){MinHeight=170};
    private readonly ComboBox snap=new(){ItemsSource=new[]{"fresh","low","high"},SelectedIndex=0,MinWidth=130};
    private readonly TextBox size=new(){MinWidth=90,MaxLength=24};
    private readonly TextBox stop=new(){MinWidth=100,MaxLength=24};
    private readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap};
    private bool busy;
    internal PositionsWindow(HttpClient api,Func<object,bool,Task<Submission>> submit)
    {
        UseTheme(UiTheme.ForWindow(nameof(PositionsWindow)));
        this.api=api;this.submit=submit;
        Title=BuildInfo.WithVersion("Positions and pending orders | Simulation");Width=800;Height=495;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var root=new StackPanel { Margin=new Thickness(17) };
        Content=new ScrollViewer { Content=root, VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
        root.Children.Add(new TextBlock { Text="Simulation · no live orders",FontSize=21,FontWeight=FontWeights.Bold,Margin=new Thickness(0,0,0,8) });
        root.Children.Add(positions);
        var inputs=Row(root);
        Label(inputs,"Snapshot:");inputs.Children.Add(snap);Label(inputs,"Reduce by:");inputs.Children.Add(size);
        Label(inputs,"New stop:");inputs.Children.Add(stop);
        var actions=Row(root);
        Add(actions,"Cancel order",async()=>await Run("cancel"));
        Add(actions,"Fill pending order",async()=>await Run("fill"));
        Add(actions,"Change stop",async()=>await Run("amend-stop"));
        Add(actions,"Reduce",async()=>await Run("reduce"));
        Add(actions,"Close",async()=>await Run("close"));
        Add(actions,"Refresh",async()=>await Reload());
        root.Children.Add(status);
        Loaded+=async(_,_)=>await Reload();
    }
    private static WrapPanel Row(Panel box){var row=new WrapPanel { Margin=new Thickness(0,10,0,10) };box.Children.Add(row);return row;}
    private static void Label(Panel p,string text)=>p.Children.Add(new TextBlock { Text=text,Margin=new Thickness(8,0,5,0),VerticalAlignment=VerticalAlignment.Center });
    private static void Add(Panel p,string text,Func<Task> run)
    {
        var b=new Button { Content=text,Margin=new Thickness(0,0,6,6),Padding=new Thickness(8,5,8,5) };
        b.Click+=async(_,_)=>await run();p.Children.Add(b);
    }
    private async Task Reload()
    {
        try
        {
            var data=await api.GetFromJsonAsync<Dashboard>("v1/dashboard");
            if(data?.Mode!="replay")throw new InvalidOperationException();
            var old=(positions.SelectedItem as HoldingView)?.Id;
            var items=data.Holdings??[];
            positions.ItemsSource=items;
            positions.SelectedItem=items.FirstOrDefault(x=>x.Id==old);
            status.Text=$"Positions: {items.Count(x=>x.Kind=="open")} · Pending orders: {items.Count(x=>x.Kind=="pending")} · Aggregate risk: {data.ReservedRisk:G}";
        }
        catch {status.Text="Could not load positions."; }
    }
    private static bool Parse(string value,out decimal d)=>decimal.TryParse(value.Trim(),NumberStyles.AllowDecimalPoint,
        CultureInfo.GetCultureInfo("ru-RU"),out d)||decimal.TryParse(value.Trim(),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out d);
    private async Task Run(string action)
    {
        if(busy)return;
        if(positions.SelectedItem is not HoldingView item){status.Text="Select a position or order.";return;}
        decimal qty=0,st=0;
        if(action=="reduce"&&!Parse(size.Text,out qty)){status.Text="Enter a reduction quantity.";return;}
        if(action=="amend-stop"&&!Parse(stop.Text,out st)){status.Text="Enter the new stop price.";return;}
        if(action=="fill"&&!GateWindow.Confirm(this,"Simulate filling the selected pending order?",
            "Confirm"))return;
        busy=true;
        try
        {
            var d=(await submit(new {requestId="position-"+Guid.NewGuid().ToString("N"),action,targetId=item.Id,
                symbol=item.Symbol,snapshotId=(string)snap.SelectedItem,quantity=qty,stop=st},action=="fill")).Decision;
            await Reload();
            status.Text=MainWindow.Outcome(d.Outcome)+": "+MainWindow.Reason(d.Reason)+". · "+status.Text;
        }
        catch {status.Text="No response received. Refresh before retrying.";}
        finally {busy=false;}
    }
}

