using DexterRiskGate.Shared;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DexterRiskGate.Desktop;

internal sealed class AdvancedSettingsWindow : GateWindow
{
    private readonly StackPanel grid = new() { Margin = new Thickness(20,10,20,16) };
    private readonly TextBlock error = new() { TextWrapping=TextWrapping.Wrap, Foreground=UiTheme.ForWindow(nameof(AdvancedSettingsWindow)).Brush("Danger") };
    private readonly Dictionary<string,(string Type,Control Input)> fields = new();
    internal AdvancedRisk Result { get; private set; }
    static readonly CultureInfo Ru=CultureInfo.GetCultureInfo("ru-RU");

    internal AdvancedSettingsWindow(AdvancedRisk current)
    {
        UseTheme(UiTheme.ForWindow(nameof(AdvancedSettingsWindow)));
        Result=current;
        Title=BuildInfo.WithVersion("Position and session rules | Dexter RiskGate");
        Width=660; Height=675; MinHeight=450; MinWidth=520; WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var dock=new DockPanel();
        var footer=new StackPanel { Margin=new Thickness(20,4,20,12) };
        DockPanel.SetDock(footer,Dock.Bottom); dock.Children.Add(footer);
        footer.Children.Add(error);
        var row=new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Right };
        footer.Children.Add(row);
        var cancel=new Button { Content="Cancel", IsCancel=true, Padding=new Thickness(14,5,14,5) };
        var save=new Button { Content="Apply to form", IsDefault=true, Padding=new Thickness(14,5,14,5), Margin=new Thickness(7,0,0,0) };
        save.Click += (_,_)=>Save(); row.Children.Add(cancel); row.Children.Add(save);
        dock.Children.Add(new ScrollViewer { Content=grid, VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
        Content=dock;
        var values=JsonSerializer.SerializeToNode(current,RiskPolicyFile.Json)!.AsObject();
        Section("Entry risk and stop-loss");
        Info("100 basis points (bps) = 1%. Fees and slippage allowance apply on entry and exit.");
        Field("feeBpsPerSide","Fee per side, bps","decimal",values);
        Field("slippageBpsPerSide","Slippage per side, bps","decimal",values);
        Field("requireStop","Require stop on entry","bool",values);
        Field("minStopPercent","Minimum stop distance, %","decimal",values);
        Field("maxStopPercent","Maximum stop distance, %","decimal",values);
        Field("allowWiderStop","Allow widening the stop","bool",values);
        Section("Open positions and pending orders");
        Info("Blank limits are disabled. Pending orders count toward risk, margin, and position limits.");
        Field("maxTotalRisk","Maximum aggregate risk","decimal?",values);
        Field("maxSymbolNotional","Maximum notional per symbol","decimal?",values);
        Field("maxPositions","Maximum positions and entry orders","int?",values);
        Field("maxLeverage","Maximum leverage","decimal",values);
        Field("simulatedCapital","Equity for margin checks if not set in Risk Settings","decimal?",values);
        Section("Daily limits and data freshness");
        Field("dailyLossLimit","Daily loss limit","decimal?",values);
        Field("countUnrealized","Include unrealized P&L","bool",values);
        Field("tradingDayStartUtc","Trading day start, UTC (HH:MM)","text",values);
        Field("signalMaxAgeSeconds","Maximum signal age, seconds","int",values);
        Info("Set the quote age limit in the main Risk Settings window.");
        Section("Permissions and limit breach handling");
        Field("symbols","Allowed symbols, comma-separated","text",values);
        Field("agentActions","Agent actions, comma-separated","text",values);
        Info("open: enter; reserve: place pending entry; cancel: cancel; amend-stop: change stop; reduce: reduce size; close: exit.");
        Field("requireEntryApproval","Require operator approval for new entries","bool",values);
        Field("allowRiskReduction","Allow cancel, close, and reduce independently of entries","bool",values);
        Field("breachBehavior","When an entry limit is breached","reaction",values);
        Info("After applying, select Save in Risk Settings.");
    }
    private void Section(string text) => grid.Children.Add(new TextBlock { Text=text, FontSize=19, FontWeight=FontWeights.Bold, Margin=new Thickness(0,14,0,6) });
    private void Info(string text) => grid.Children.Add(new TextBlock { Text=text, TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,4,0,6) });
    private void Field(string key,string label,string type,JsonObject values)
    {
        var n=values[key];
        Control input;
        if(type=="bool")
            input=new CheckBox { Content=label, IsChecked=n?.GetValue<bool>() == true, Margin=new Thickness(0,4,0,6) };
        else
        {
            Info(label);
            if(type=="reaction")
            {
                var combo=new ComboBox { ItemsSource=new[]{"Reject","Reduce to fit limit","Block new entries for the rest of the trading day"},
                    SelectedIndex=n?.GetValue<string>() switch { "resize"=>1,"block"=>2,_=>0 } };
                input=combo;
            }
            else input=new TextBox { Text=type=="text" ? n?.GetValue<string>() ?? "" : n?.ToString().Replace(".",",") ?? "", MinHeight=25,
                Padding=new Thickness(4), MaxLength=type=="text"?512:24 };
            System.Windows.Automation.AutomationProperties.SetName(input,label);
        }
        fields[key]=(type,input); grid.Children.Add(input);
    }
    private void Save()
    {
        try
        {
            var result=new JsonObject { ["enabled"]=true };
            foreach(var (key,f) in fields)
            {
                if(f.Input is CheckBox check) { result[key]=check.IsChecked==true; continue; }
                if(f.Input is ComboBox combo) { result[key]=new[]{"reject","resize","block"}[Math.Max(0,combo.SelectedIndex)]; continue; }
                var text=((TextBox)f.Input).Text.Trim();
                var label=System.Windows.Automation.AutomationProperties.GetName(f.Input);
                if(f.Type=="text") { result[key]=text; continue; }
                if(f.Type.EndsWith('?') && text.Length==0) {result[key]=null;continue;}
                if (f.Type.StartsWith("int") && int.TryParse(text,NumberStyles.None,Ru,out var i)) {result[key]=i;continue;}
                var style=NumberStyles.AllowDecimalPoint|NumberStyles.AllowLeadingSign;
                if (f.Type.StartsWith("decimal") && (decimal.TryParse(text,style,Ru,out var d) ||
                    decimal.TryParse(text,style,CultureInfo.InvariantCulture,out d))) {result[key]=d;continue;}
                throw new InvalidDataException("Check the value: "+label);
            }
            var next=result.Deserialize<AdvancedRisk>(RiskPolicyFile.Json)!; next.Validate(); Result=next;
            DialogResult=true;
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException) { error.Text=ex.Message; }
    }
}

