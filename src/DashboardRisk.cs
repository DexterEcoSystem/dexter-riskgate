using DexterRiskGate.Shared;

sealed partial class Policy
{
    private Snapshot? FreshMark(string symbol,RiskLimits limits) => snapshots.Values
        .Where(q=>q.Symbol==symbol && q.ObservedAtUtc<=replay.AsOfUtc && replay.AsOfUtc-q.ObservedAtUtc<=TimeSpan.FromSeconds(limits.MaxSnapshotAgeSeconds)
            && q.Mark is >=0.00000001m and <=MaxInput)
        .OrderByDescending(q=>q.ObservedAtUtc).FirstOrDefault();

    private static decimal ExitPnl(Holding h,decimal mark) => h.Quantity*((h.Side=="long" ? mark-h.Entry : h.Entry-mark)
        -(h.Entry+mark)*(h.FeeBps+h.SlippageBps)/10000m);

    public object DashboardRisk(JournalView v,RiskLimits? limits,DateTimeOffset now)
    {
        var a=limits?.Advanced;
        decimal? pnl=a is null ? null : v.Realized.Where(x=>Day(x.At,a)==Day(now,a)).Sum(x=>x.Amount);
        if(limits is not null && a?.CountUnrealized==true)
            foreach(var h in v.Holdings.Where(h=>h.Kind=="open"))
                if(FreshMark(h.Symbol,limits)?.Mark is decimal price) pnl+=ExitPnl(h,price); else {pnl=null;break;}
        var books=snapshots.Values.GroupBy(s=>s.Symbol).OrderBy(g=>g.Key).Select(g=>{
            var newest=g.Where(s=>s.ObservedAtUtc<=replay.AsOfUtc).MaxBy(s=>s.ObservedAtUtc);
            decimal? age=newest is null ? null : (decimal)(replay.AsOfUtc-newest.ObservedAtUtc).TotalSeconds;
            return new {symbol=g.Key,ageSeconds=age,limitSeconds=limits?.MaxSnapshotAgeSeconds,
                fresh=age is not null && limits is not null && age<=limits.MaxSnapshotAgeSeconds};
        }).ToArray();
        return new {v.EntriesPaused, policyLock=a is not null && v.LockedAt is DateTimeOffset at && Day(at,a)==Day(now,a),
            dailyLossReached=a?.DailyLossLimit is decimal loss && -pnl>=loss, dailyPnl=pnl, dailyLossLimit=a?.DailyLossLimit,
            dayStartUtc=a?.TradingDayStartUtc,countUnrealized=a?.CountUnrealized,approvalRequired=a?.RequireEntryApproval,
            advancedEnabled=a?.Enabled,maxTotalRisk=a?.MaxTotalRisk,books,
            positionRisk=v.Holdings.Where(h=>h.Kind=="open").Sum(h=>h.Quantity*h.UnitRisk),
            pendingRisk=v.Holdings.Where(h=>h.Kind=="pending").Sum(h=>h.Quantity*h.UnitRisk)};
    }

    public (Decision,PortfolioChange?) EvaluateControl(Proposal p,RiskLimits? limits,Portfolio portfolio,DateTimeOffset now)
    {
        (Decision,PortfolioChange?) Result(string reason,PortfolioChange? change=null) =>
            (new Decision("replay",change is null?"reject":"pass",reason,limits?.Version??"unavailable",
                replaySha256,replay.AsOfUtc,null,null,null,Action:p.Action),change);
        if(p.Action=="pause-entries") return Result("entries_paused",new(PauseEntries:true));
        if(p.Action=="resume-entries") return Result("entries_resumed",new(PauseEntries:false));
        var open=portfolio.Items.Values.Where(h=>h.Kind=="open").ToArray();
        decimal pnl=0;
        foreach(var holding in open)
        {
            if(limits is null) return Result("policy_unavailable");
            if(FreshMark(holding.Symbol,limits)?.Mark is not decimal price) return Result("mark_missing");
            pnl+=ExitPnl(holding,price);
        }
        return Result("portfolio_flattened",new(PauseEntries:true,RemoveBatch:portfolio.Items.Keys.ToArray(),
            Realized:open.Length>0 ? new Realized(now,pnl) : null));
    }
}
