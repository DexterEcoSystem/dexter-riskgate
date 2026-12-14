using System.Security.Cryptography;
using System.Text;

sealed record MarketContract(string Symbol,string Quote,int Digits,decimal FundingPercent,decimal VolumeScale,decimal OpenInterest);
sealed record SimCandle(DateTimeOffset Time,decimal Open,decimal High,decimal Low,decimal Close,decimal Volume);
sealed record SimDepth(decimal Price,decimal Size,decimal Total,bool Wall);
sealed record SimTrade(DateTimeOffset Time,decimal Price,decimal Size,string Side);

sealed partial class Policy
{
    private static readonly MarketContract[] DemoContracts =
    [
        new("BTCUSDT","USDT",1,0.00730m,30m,26000000000m),
        new("BTCUSDC","USDC",1,0.00871m,23m,14200000000m),
        new("BCHUSDT","USDT",2,-0.02747m,5000m,1950000000m),
        new("DOGEUSDT","USDT",5,0.00315m,40000000m,1150000000m),
        new("ETHUSDT","USDT",2,0.01000m,1000m,16100000000m),
        new("ETHUSDC","USDC",2,0.01000m,660m,7900000000m),
        new("BNBUSDT","USDT",2,0m,2200m,4800000000m),
        new("XRPUSDT","USDT",4,0.00878m,1800000m,3800000000m)
    ];
    internal object? ReadDemoMarket(string id)
    {
        if(!snapshots.TryGetValue(id,out var s)||s.Mark is not (>=0.00000001m and <=MaxInput))return null;
        var c=DemoContracts.FirstOrDefault(x=>x.Symbol==s.Symbol);
        if(c is null)return null;
        var mark=s.Mark.Value;
        decimal Round(decimal n)=>decimal.Round(n,c.Digits,MidpointRounding.AwayFromZero);
        var seed=SHA256.HashData(Encoding.UTF8.GetBytes(s.Symbol));
        var random=new Random(System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(seed));
        decimal Next(decimal low,decimal high)=>low+(high-low)*(decimal)random.NextDouble();
        var tick=1m;for(var d=0;d<c.Digits;d++)tick/=10m;
        var halfSpread=Math.Max(tick,Round(mark*0.000125m));
        var last=Round(mark+halfSpread*(seed[5]%2==0?-1:1));
        var candles=new SimCandle[96];
        var close=last;
        for(var i=candles.Length-1;i>=0;i--)
        {
            var open=Round(Math.Max(tick,close*(1+Next(-0.007m,0.007m))));
            var hi=Round(Math.Max(open,close)*(1+Next(0.001m,0.004m)));
            var lo=Round(Math.Max(tick,Math.Min(open,close)*(1-Next(0.001m,0.004m))));
            candles[i]=new(s.ObservedAtUtc.AddHours(i-candles.Length+1),open,hi,lo,close,decimal.Round(c.VolumeScale*Next(4m,24m),3));
            close=open;
        }
        var day=candles[^24..];
        var asks=new SimDepth[8];var bids=new SimDepth[8];
        decimal askTotal=0,bidTotal=0;
        for(var i=0;i<8;i++)
        {
            var ap=Round(mark+halfSpread*(i+1));var bp=Round(Math.Max(tick,mark-halfSpread*(i+1)));
            var aq=decimal.Round(c.VolumeScale*Next(0.008m,0.06m),4);
            var bq=decimal.Round(c.VolumeScale*Next(0.008m,0.06m),4);
            var wall=s.LiquidityIntact==true && i==2;
            if(wall)bq=decimal.Round(c.VolumeScale*0.48m,4);
            askTotal+=aq;bidTotal+=bq;asks[i]=new(ap,aq,askTotal,false);bids[i]=new(bp,bq,bidTotal,wall);
        }
        var trades=Enumerable.Range(0,12).Select(i=>{
            var buy=i==0?last>=mark:random.Next(2)==0;
            return new SimTrade(s.ObservedAtUtc.AddSeconds(-3*i),i==0?last:buy?asks[0].Price:bids[0].Price,
                decimal.Round(c.VolumeScale*Next(0.0003m,0.012m),4),buy?"buy":"sell");
        }).ToArray();
        return new {mode="replay",synthetic=true,snapshotId=s.Id,s.Symbol,c.Quote,priceDecimals=c.Digits,s.ObservedAtUtc,
            replay.AsOfUtc,s.LiquidityIntact,ageSeconds=(decimal)(replay.AsOfUtc-s.ObservedAtUtc).TotalSeconds,
            last,mark,index=Round(mark*(1+(seed[7]%7-3)*0.0001m)),c.FundingPercent,
            change24hPercent=(last/day[0].Open-1)*100,high24h=day.Max(x=>x.High),low24h=day.Min(x=>x.Low),
            baseVolume24h=day.Sum(x=>x.Volume),quoteVolume24h=day.Sum(x=>x.Volume*x.Close),c.OpenInterest,
            spread=asks[0].Price-bids[0].Price,spreadBps=(asks[0].Price-bids[0].Price)*10000/mark,candles,asks,bids,trades};
    }
}
