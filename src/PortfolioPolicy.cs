using DexterRiskGate.Shared;

sealed record Holding(string Id, string Kind, string Symbol, string Side, decimal Quantity, decimal Entry, decimal Stop,
    decimal Leverage, decimal UnitRisk, decimal FeeBps, decimal SlippageBps, DateTimeOffset? SignalAtUtc = null);
sealed record Realized(DateTimeOffset At, decimal Amount);
sealed record PortfolioChange(string? Remove = null, Holding? Upsert = null, Realized? Realized = null, DateTimeOffset? LockAt = null, bool? PauseEntries = null, string[]? RemoveBatch = null);
sealed class Portfolio
{
    private readonly Dictionary<string,Holding> items = new(StringComparer.Ordinal);
    private readonly List<Realized> realized = new();
    public IReadOnlyDictionary<string,Holding> Items => items;
    public IReadOnlyList<Realized> Realized => realized;
    public DateTimeOffset? LockedAt { get; private set; }
    public bool EntriesPaused {get;private set;}
    public decimal ReservedRisk => items.Values.Sum(x => x.UnitRisk * x.Quantity);
    public void Apply(PortfolioChange c)
    {
        if(c.PauseEntries is bool paused) EntriesPaused=paused;
        if(c.RemoveBatch is not null) foreach(var id in c.RemoveBatch) items.Remove(id);
        if(c.Remove is not null) items.Remove(c.Remove);
        if(c.Upsert is not null) items[c.Upsert.Id] = c.Upsert;
        if(c.Realized is not null)
        {
            realized.Add(c.Realized);
            realized.RemoveAll(x=> x.At < c.Realized.At.AddDays(-3));
        }
        if(c.LockAt is not null) LockedAt = c.LockAt;
    }
}

sealed partial class Policy
{
    internal (Decision Decision, PortfolioChange? Change) EvaluateAdvanced(Proposal p, RiskLimits limits, Portfolio portfolio,
        DateTimeOffset now, bool isOperator)
    {
        var a = limits.Advanced!;
        var action = p.Action ?? "open";
        snapshots.TryGetValue(p.SnapshotId ?? "", out var s);
        var day = Day(now, a);
        var pnl = portfolio.Realized.Where(x=>Day(x.At,a) == day).Sum(x=>x.Amount);
        var trace = new List<RiskCheck>();
        var equity = limits.ReplayEquity ?? a.SimulatedCapital;
        (Decision,PortfolioChange?) Result(string code, PortfolioChange? change = null, decimal? notional = null,
            decimal? risk = null, decimal? quantity = null, bool? adjusted = null, decimal? projected = null)
            => (new Decision("replay", code == "checks_passed" ? "pass" : "reject", code, limits.Version, replaySha256,
                replay.AsOfUtc, s?.ObservedAtUtc, notional, risk, equity is decimal e ? risk*100m/e : null,
                limits.MaxRiskPerTradePercent, limits.PerTradeBudget,
                Action:action, EffectiveQuantity:quantity, QuantityAdjusted:adjusted, PortfolioRisk:projected ?? portfolio.ReservedRisk,
                DayPnl:pnl, Checks:trace.ToArray()), change);

        if (!a.Enabled) return Result("advanced_disabled");
        if (action is not ("open" or "reserve" or "cancel" or "amend-stop" or "reduce" or "close" or "fill"))
            return Result("action_not_allowed");
        if (action == "fill" && !isOperator) return Result("approval_required");
        if (!isOperator && !AdvancedRisk.Split(a.AgentActions).Contains(action,StringComparer.Ordinal))
            return Result("action_not_allowed");
        bool newEntry = action is "open" or "reserve" or "fill";
        if (newEntry && portfolio.EntriesPaused) return Result("operator_paused");
        if (!newEntry && !a.AllowRiskReduction && action is ("cancel" or "reduce" or "close"))
            return Result("exit_not_allowed");

        Holding? target = null;
        if (action is not ("open" or "reserve"))
        {
            if (!ValidId(p.TargetId) || !portfolio.Items.TryGetValue(p.TargetId!,out target))
                return Result("target_not_found");
            if ((action is "cancel" or "fill") != (target.Kind == "pending"))
                return Result("target_kind_invalid");
            if (p.Symbol is not null && p.Symbol != target.Symbol) return Result("symbol_mismatch");
        }
        var symbol = target?.Symbol ?? p.Symbol;
        if (!ValidSymbol(symbol)) return Result("invalid_proposal");
        if (newEntry && !AdvancedRisk.Split(a.Symbols).Contains(symbol!,StringComparer.Ordinal))
            return Result("symbol_not_allowed");

        // Cancellations never need a market price or an unexpired entry signal.
        if (action == "cancel") return Result("checks_passed",new(Remove:target!.Id),projected: portfolio.ReservedRisk-target.UnitRisk*target.Quantity);
        if (newEntry && a.RequireEntryApproval && !isOperator) return Result("approval_required");
        var signal = action=="fill" ? target!.SignalAtUtc : p.SignalAtUtc;
        if (newEntry)
        {
            decimal? age = signal is DateTimeOffset time ? (decimal)(now-time).TotalSeconds : null;
            trace.Add(new("signal_age",age,a.SignalMaxAgeSeconds,age >= -2 && age <= a.SignalMaxAgeSeconds,-2));
        }
        if (newEntry && (signal is null || signal > now.AddSeconds(2) ||
            now - signal > TimeSpan.FromSeconds(a.SignalMaxAgeSeconds)))
            return Result("stale_signal",action=="fill" ? new(Remove:target!.Id) : null);
        if (s is null) return Result("snapshot_not_found");
        if (s.Symbol != symbol) return Result("symbol_mismatch");
        var ageSeconds=(decimal)(replay.AsOfUtc-s.ObservedAtUtc).TotalSeconds;
        trace.Add(new("snapshot_age",ageSeconds,limits.MaxSnapshotAgeSeconds,ageSeconds>=0 && ageSeconds<=limits.MaxSnapshotAgeSeconds,0));
        if (s.ObservedAtUtc > replay.AsOfUtc) return Result("future_snapshot");
        if (replay.AsOfUtc - s.ObservedAtUtc > TimeSpan.FromSeconds(limits.MaxSnapshotAgeSeconds)) return Result("stale_snapshot");
        if (s.Mark is not (>=0.00000001m and <=MaxInput)) return Result("mark_missing");
        var mark = s.Mark.Value;
        if (action is "close" or "reduce")
        {
            var qty = action == "close" ? target!.Quantity : p.Quantity;
            if (qty <= 0 || qty > target!.Quantity) return Result("invalid_reduce_quantity");
            var effect = (target.Side == "long" ? mark-target.Entry : target.Entry-mark)
                         -(target.Entry+mark)*(target.FeeBps+target.SlippageBps)/10000m;
            var remainder=target.Quantity-qty;
            var realizedRecord = new Realized(now,qty*effect);
            pnl += realizedRecord.Amount;
            return Result("checks_passed",new(Remove:target.Id,
                Upsert: remainder > 0 ? target with { Quantity = remainder } : null, Realized:realizedRecord),
                quantity:qty, projected:portfolio.ReservedRisk-target.UnitRisk*qty);
        }
        if (newEntry && limits.RequireLiquidity) trace.Add(new("liquidity",s.LiquidityIntact is bool l ? (l ? 1m : 0m) : null,1,s.LiquidityIntact==true));
        if (newEntry && limits.RequireLiquidity && s.LiquidityIntact != true)
            return Result(s.LiquidityIntact is false ? "liquidity_removed" : "liquidity_unknown");

        var side = target?.Side ?? p.Side;
        var quantity = target?.Quantity ?? p.Quantity;
        var stop = action == "amend-stop" ? p.Stop : target?.Stop ?? p.Stop;
        var leverage = target?.Leverage ?? (p.Leverage ?? 1m);
        var entryPrice = action is "fill" or "open" ? mark : target?.Entry ?? p.Entry;
        if (side is not ("long" or "short") || quantity is < 0.00000001m or > MaxInput ||
            entryPrice is < 0.00000001m or > MaxInput || stop is < 0 or > MaxInput || (stop > 0 && stop < 0.00000001m) || leverage is < 1m or > 200m)
            return Result("invalid_proposal");
        if (stop == 0 && (a.RequireStop || side == "short")) return Result("stop_required");
        if (stop > 0)
        {
            var anchor = action == "reserve" ? entryPrice : mark;
            if (side == "long" ? stop >= anchor : stop <= anchor) return Result("invalid_stop");
            var distance = Math.Abs(entryPrice-stop)*100m/entryPrice;
            trace.Add(new("stop_distance",distance,a.MaxStopPercent,distance>=a.MinStopPercent && distance<=a.MaxStopPercent,a.MinStopPercent));
            if (distance < a.MinStopPercent || distance > a.MaxStopPercent) return Result("stop_distance_limit");
        }
        if (action == "amend-stop" && target!.Stop > 0 && (!a.AllowWiderStop &&
            (stop == 0 || (side == "long" ? stop < target.Stop : stop > target.Stop))))
            return Result("wider_stop_not_allowed");
        if (action == "fill" && (side == "long" ? mark > target!.Entry : mark < target!.Entry))
            return Result("pending_price_not_reached");

        var others=portfolio.Items.Values.Where(x=>x.Id!=target?.Id).ToArray();
        var othersRisk=others.Sum(x=>x.Quantity*x.UnitRisk);
        var unitRisk=UnitRisk(side, entryPrice, stop, a.FeeBpsPerSide, a.SlippageBpsPerSide);
        var dayLocked = portfolio.LockedAt is DateTimeOffset tick && Day(tick,a) == day;
        if (newEntry)
        {
            if (dayLocked) return Result("entry_locked");
            if (a.DailyLossLimit.HasValue && a.CountUnrealized)
            {
                foreach (var h in portfolio.Items.Values.Where(x=>x.Kind=="open"))
                {
                    if (FreshMark(h.Symbol,limits)?.Mark is not decimal price) return Result("mark_missing");
                    pnl += ExitPnl(h,price);
                }
            }
            if(a.DailyLossLimit is decimal dailyCap) trace.Add(new("daily_loss_limit",-pnl,dailyCap,-pnl<dailyCap));
            if (a.DailyLossLimit is decimal loss && -pnl >= loss)
                return Result("daily_loss_limit",a.BreachBehavior=="block" ? new(LockAt:now) : null);
        }
        // Tightening an existing stop must remain possible even when other positions already exhaust entry budgets.
        if (action == "amend-stop" && unitRisk <= target!.UnitRisk)
        {
            var tighter = target with { Stop=stop, UnitRisk=unitRisk, FeeBps=a.FeeBpsPerSide, SlippageBps=a.SlippageBpsPerSide };
            return Result("checks_passed",new(Upsert:tighter),quantity:quantity,
                risk:quantity*unitRisk,projected:othersRisk+quantity*unitRisk);
        }
        var count = others.Length + 1; // Pending entries reserve one position slot.
        string? firstFailure = null;
        decimal maxQty = quantity;
        void Check(string code, decimal cap, decimal actual, decimal limit)
        {
            trace.Add(new(code,actual,limit,cap>=quantity));
            if (cap >= quantity) return;
            firstFailure ??= code;
            maxQty = Math.Min(maxQty,cap);
        }
        var leverageCap=equity.HasValue ? a.MaxLeverage : 1m;
        Check("leverage_limit",leverage>leverageCap ? 0 : quantity,leverage,leverageCap);
        var positionCap=a.MaxPositions ?? 200;
        Check("position_count_limit",count>positionCap ? 0 : quantity,count,positionCap);
        Check("notional_limit",limits.MaxNotional/entryPrice,quantity*entryPrice,limits.MaxNotional);
        if (a.MaxSymbolNotional is decimal symbolLimit)
        {
            var used=others.Where(x=>x.Symbol==symbol).Sum(x=>x.Quantity*x.Entry);
            Check("symbol_position_limit",(symbolLimit-used)/entryPrice,used+quantity*entryPrice,symbolLimit);
        }
        if (equity is decimal available)
        {
            var used=others.Sum(x=>x.Quantity*x.Entry/x.Leverage);
            Check("margin_limit",(available-used)*leverage/entryPrice,used+quantity*entryPrice/leverage,available);
        }
        if (unitRisk>0)
        {
            Check("risk_limit",limits.MaxStopDistanceRisk/unitRisk,quantity*unitRisk,limits.MaxStopDistanceRisk);
            if (limits.PerTradeBudget is decimal budget) Check("risk_per_trade_limit",budget/unitRisk,quantity*unitRisk,budget);
            if (a.MaxTotalRisk is decimal total) Check("aggregate_risk_limit",(total-othersRisk)/unitRisk,othersRisk+quantity*unitRisk,total);
        }
        else if (a.MaxTotalRisk is decimal tot && othersRisk > tot) Check("aggregate_risk_limit",0,othersRisk,tot);
        bool adjusted = false;
        if(firstFailure is not null)
        {
            var fits = maxQty>0 && a.BreachBehavior=="resize" && action is ("open" or "reserve");
            var resized = fits ? decimal.Round(maxQty,8,MidpointRounding.ToZero) : 0m;
            if (resized <= 0)
                return Result(firstFailure,newEntry && a.BreachBehavior=="block" ? new(LockAt:now) : null,
                    quantity*entryPrice,quantity*unitRisk,projected:othersRisk+quantity*unitRisk);
            quantity = resized;
            adjusted=true;
        }
        var item = new Holding(target?.Id ?? p.RequestId!,action=="reserve" ? "pending" : "open",
            symbol!,side,quantity,entryPrice,stop,leverage,unitRisk,a.FeeBpsPerSide,a.SlippageBpsPerSide, action=="reserve" ? signal : null);
        return Result("checks_passed",new(Upsert:item),quantity*entryPrice,quantity*unitRisk,
            quantity,adjusted,othersRisk+quantity*unitRisk);
    }

    // This buffer is a replay estimate, not a guaranteed limit on actual loss.
    static decimal UnitRisk(string side, decimal entry, decimal stop, decimal fee, decimal slip)
    {
        var loss = stop==0 ? entry : (side=="long" ? entry-stop : stop-entry);
        return Math.Max(0m,loss+(entry+(stop==0?entry:stop))*(fee+slip)/10000m);
    }
    static DateTime Day(DateTimeOffset t, AdvancedRisk cfg) => (t.UtcDateTime-cfg.DayStart).Date;
}

