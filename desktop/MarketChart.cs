using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace DexterRiskGate.Desktop;

public sealed class MarketChart:FrameworkElement
{
    public MarketChart()
    {
        Loaded += (_, _) => UiTheme.Market.Changed += InvalidateVisual;
        Unloaded += (_, _) => UiTheme.Market.Changed -= InvalidateVisual;
    }
    private static readonly Brush GridInk=UiTheme.Market.Brush("ChartGrid"), Sub=UiTheme.Market.Brush("Subtle"), Back=UiTheme.Market.Brush("ChartBg"),
        Up=UiTheme.Market.Brush("Success"), Down=UiTheme.Market.Brush("Danger"), UpVolume=UiTheme.Market.Brush("UpVolume"),
        DownVolume=UiTheme.Market.Brush("DownVolume"), Ma7=UiTheme.Market.Brush("Gold"), Ma25=UiTheme.Market.Brush("Violet");
    private MarketData? data;
    private int count=96;
    internal void SetData(MarketData? value,int count){data=value;this.count=count;InvalidateVisual();}
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var w=ActualWidth;var h=ActualHeight;
        if(w<10||h<10)return;
        dc.DrawRectangle(Back,null,new Rect(0,0,w,h));
        var d=data;
        if(d is null||d.Candles.Length<2||w<120||h<125)return;
        var bars=d.Candles.TakeLast(count).ToArray();
        const double left=8, top=19, right=92, bottom=25;
        var pw=w-left-right;
        var ph=h-top-bottom;
        var candleH=ph*0.76;
        var yFloor=top+candleH;
        var volumeTop=yFloor+9;
        var volumeBot=h-bottom;
        var min=bars.Min(x=>x.Low);
        var max=bars.Max(x=>x.High);
        var pad=Math.Max((max-min)*0.06m,0.00000001m);
        min-=pad;max+=pad;
        var maxV=Math.Max(0.0001m,bars.Max(x=>x.Volume));
        double Y(decimal p)=>top+(double)((max-p)/(max-min))*candleH;
        var step=pw/bars.Length;
        double X(int i)=>left+(i+0.5)*step;
        var gridPen=new Pen(GridInk,1);
        var dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;
        void Text(string s,double x,double y,Brush brush,double size=11)=>dc.DrawText(new FormattedText(s,
            CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),size,brush,dpi),new Point(x,y));
        string Price(decimal p)=>p.ToString($"N{Math.Clamp(d.PriceDecimals,0,8)}",SimStyle.En);
        for(var i=0;i<=5;i++)
        {
            var y=top+candleH*i/5;
            dc.DrawLine(gridPen,new Point(left,y),new Point(w-1,y));
            Text(Price(max-(max-min)*i/5),left+pw+7,y-7,Sub);
        }
        for(var i=0;i<6;i++)
        {
            var index=i*(bars.Length-1)/5;
            var x=X(index);dc.DrawLine(gridPen,new Point(x,top),new Point(x,volumeBot));
            Text(bars[index].Time.UtcDateTime.ToString("dd.MM HH:mm",CultureInfo.InvariantCulture),Math.Max(left,x-29),volumeBot+5,Sub,10);
        }
        var body=Math.Max(1.5,step*0.65);
        for(var i=0;i<bars.Length;i++)
        {
            var c=bars[i];var x=X(i);var increasing=c.Close>=c.Open;var ink=increasing?Up:Down;
            dc.DrawLine(new Pen(ink,1),new Point(x,Y(c.High)),new Point(x,Y(c.Low)));
            dc.DrawRectangle(ink,null,new Rect(x-body/2,Math.Min(Y(c.Open),Y(c.Close)),body,Math.Max(1,Math.Abs(Y(c.Open)-Y(c.Close)))));
            var v=(double)(c.Volume/maxV)*Math.Max(1,volumeBot-volumeTop);
            dc.DrawRectangle(increasing?UpVolume:DownVolume,null,new Rect(x-body/2,volumeBot-v,body,v));
        }
        void DrawAverage(int n,Brush b)
        {
            Point? prev=null;var pen=new Pen(b,1.1);
            for(var i=0;i<bars.Length;i++)
            {
                var end=d.Candles.Length-bars.Length+i;
                if(end<n-1)continue;
                decimal total=0;
                for(var j=end-n+1;j<=end;j++) total+=d.Candles[j].Close;
                var point=new Point(X(i),Y(total/n));
                // In a zoomed view the beginning of the moving average can be off-scale.
                if(prev is Point last&&last.Y>=top&&last.Y<=yFloor&&point.Y>=top&&point.Y<=yFloor)dc.DrawLine(pen,last,point);
                prev=point;
            }
        }
        DrawAverage(7,Ma7);DrawAverage(25,Ma25);
        Text("MA 7",left+4,2,Ma7,11);Text("MA 25",left+53,2,Ma25,11);
        var markPen=new Pen(Up,1){DashStyle=DashStyles.Dash};
        var lastY=Y(d.Last);
        dc.DrawLine(markPen,new Point(left,lastY),new Point(left+pw,lastY));
        dc.DrawRectangle(Up,null,new Rect(left+pw+4,lastY-9,right-8,18));Text(Price(d.Last),left+pw+8,lastY-8,Back,11);
        Text("Volume",left+3,volumeTop,Sub,10);
        Text(SimStyle.F(maxV),left+pw+7,volumeTop,Sub,10);
    }
}
