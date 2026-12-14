using System.Text.RegularExpressions;
using DexterRiskGate.Shared;

sealed record Proposal(string? RequestId, string? SnapshotId, string? Symbol, string? Side,
    decimal Quantity, decimal Entry, decimal Stop, string? Action = null, string? TargetId = null,
    DateTimeOffset? SignalAtUtc = null, decimal? Leverage = null);
sealed record Snapshot(string Id, string Symbol, DateTimeOffset ObservedAtUtc, bool? LiquidityIntact, decimal? Mark = null);
sealed record Replay(DateTimeOffset AsOfUtc, Snapshot[] Snapshots);
sealed record Decision(string Mode, string Outcome, string Reason, string PolicyVersion, string ReplaySha256,
    DateTimeOffset ReplayTimeUtc, DateTimeOffset? SnapshotTimeUtc, decimal? Notional, decimal? StopDistanceRisk,
    decimal? RiskPercentOfEquity = null, decimal? MaxRiskPerTradePercent = null, decimal? PerTradeBudget = null, string? Action = null,
    decimal? EffectiveQuantity = null, bool? QuantityAdjusted = null, decimal? PortfolioRisk = null, decimal? DayPnl = null, RiskCheck[]? Checks = null);
sealed record RiskCheck(string Rule, decimal? Actual, decimal? Limit, bool Passed, decimal? Minimum = null);
sealed record AuditEntry(DateTimeOffset LoggedAtUtc, Proposal Proposal, Decision Decision, ExchangeReceipt? ExchangeReceipt, PortfolioChange? PortfolioChange = null, bool Operator = false);

sealed partial class Policy
{
    public const string Version = "demo-v1";
    public const decimal MaxInput = 1_000_000_000m;
    private readonly Replay replay;
    private readonly string replaySha256;
    private readonly Dictionary<string, Snapshot> snapshots;

    public Policy(Replay replay, string replaySha256)
    {
        if (replay.AsOfUtc == default || replay.Snapshots is null || replay.Snapshots.Length == 0 ||
            replay.Snapshots.Any(s => s is null || !ValidId(s.Id) || !ValidSymbol(s.Symbol) || s.ObservedAtUtc == default))
            throw new InvalidDataException("Invalid replay dataset.");
        snapshots = replay.Snapshots.ToDictionary(x => x.Id, StringComparer.Ordinal);
        this.replay = replay;
        this.replaySha256 = replaySha256;
    }

    public static bool ValidId(string? s) => s is not null &&
        Regex.IsMatch(s, @"\A[A-Za-z0-9][A-Za-z0-9_.-]{0,63}\z", RegexOptions.CultureInvariant);
    private static bool ValidSymbol(string? s) => s is not null &&
        Regex.IsMatch(s, @"\A[A-Z0-9]{3,20}\z", RegexOptions.CultureInvariant);

    public object ReplayView() => new { mode = "replay", replay.AsOfUtc, sha256 = replaySha256, replay.Snapshots };
    public Decision Evaluate(Proposal p, RiskLimits? limits)
    {
        var s = p.SnapshotId is null ? null : snapshots.GetValueOrDefault(p.SnapshotId);
        var trace=new List<RiskCheck>();
        Decision Result(string code, decimal? notional = null, decimal? risk = null) =>
            new("replay", code == "checks_passed" ? "pass" : "reject", code, limits?.Version ?? "unavailable", replaySha256,
                replay.AsOfUtc, s?.ObservedAtUtc, notional, risk,
                limits?.ReplayEquity is decimal equity && risk.HasValue ? risk.Value * 100m / equity : null,
                limits?.MaxRiskPerTradePercent, limits?.PerTradeBudget,Checks:trace.ToArray());

        if (limits is null) return Result("policy_unavailable");
        if (!ValidId(p.SnapshotId) || !ValidSymbol(p.Symbol) || p.Side is not ("long" or "short") ||
            p.Quantity is <= 0 or > MaxInput || p.Entry is <= 0 or > MaxInput || p.Stop is <= 0 or > MaxInput)
            return Result("invalid_proposal");
        if (s is null) return Result("snapshot_not_found");
        if (p.Symbol != s.Symbol) return Result("symbol_mismatch");
        var age = replay.AsOfUtc - s.ObservedAtUtc;
        trace.Add(new("snapshot_age",(decimal)age.TotalSeconds,limits.MaxSnapshotAgeSeconds,age>=TimeSpan.Zero && age.TotalSeconds<=limits.MaxSnapshotAgeSeconds,0));
        if (age < TimeSpan.Zero) return Result("future_snapshot");
        if (age > TimeSpan.FromSeconds(limits.MaxSnapshotAgeSeconds)) return Result("stale_snapshot");
        if (limits.RequireLiquidity) trace.Add(new("liquidity",s.LiquidityIntact is bool l ? (l ? 1m : 0m) : null,1,s.LiquidityIntact==true));
        if (limits.RequireLiquidity && s.LiquidityIntact != true)
            return Result(s.LiquidityIntact is false ? "liquidity_removed" : "liquidity_unknown");
        if (p.Side == "long" ? p.Stop >= p.Entry : p.Stop <= p.Entry) return Result("invalid_stop");
        var notional = p.Quantity * p.Entry;
        var risk = p.Quantity * Math.Abs(p.Entry - p.Stop);
        if (notional <= 0 || risk <= 0) return Result("precision_underflow");
        trace.Add(new("notional_limit",notional,limits.MaxNotional,notional<=limits.MaxNotional));
        if (notional > limits.MaxNotional) return Result("notional_limit", notional, risk);
        trace.Add(new("risk_limit",risk,limits.MaxStopDistanceRisk,risk<=limits.MaxStopDistanceRisk));
        if (risk > limits.MaxStopDistanceRisk) return Result("risk_limit", notional, risk);
        if (limits.PerTradeBudget is decimal cap)
        {
            trace.Add(new("risk_per_trade_limit",risk,cap,risk<=cap));
            if(risk>cap) return Result("risk_per_trade_limit",notional,risk);
        }
        return Result("checks_passed", notional, risk);
    }
}
