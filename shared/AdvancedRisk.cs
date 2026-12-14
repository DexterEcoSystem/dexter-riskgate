using System.IO;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;

namespace DexterRiskGate.Shared;

internal sealed record AdvancedRisk
{
    public bool Enabled { get; init; } = true;
    public decimal FeeBpsPerSide { get; init; } = 0;
    public decimal SlippageBpsPerSide { get; init; } = 0;
    public bool RequireStop { get; init; } = true;
    public decimal MinStopPercent { get; init; } = 0;
    public decimal MaxStopPercent { get; init; } = 100;
    public bool AllowWiderStop { get; init; }
    public decimal? MaxTotalRisk { get; init; }
    public decimal? MaxSymbolNotional { get; init; }
    public int? MaxPositions { get; init; }
    public decimal MaxLeverage { get; init; } = 1;
    public decimal? SimulatedCapital { get; init; }
    public decimal? DailyLossLimit { get; init; }
    public bool CountUnrealized { get; init; }
    public string TradingDayStartUtc { get; init; } = "00:00";
    public int SignalMaxAgeSeconds { get; init; } = 60;
    public string Symbols { get; init; } = "BTCUSDT";
    public string AgentActions { get; init; } = "open,reserve,cancel,amend-stop,reduce,close";
    public bool RequireEntryApproval { get; init; } = true;
    public string BreachBehavior { get; init; } = "reject";
    public bool AllowRiskReduction { get; init; } = true;

    public static string[] Split(string? text) => (text ?? "").Split(',',StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    [JsonIgnore] public TimeSpan DayStart => TimeSpan.ParseExact(TradingDayStartUtc,@"hh\:mm",System.Globalization.CultureInfo.InvariantCulture);
    public void Validate()
    {
        if (FeeBpsPerSide is < 0 or > 1000 || SlippageBpsPerSide is < 0 or > 1000)
            throw new InvalidDataException("Fees and slippage must be between 0 and 1000 bps per side.");
        if (MinStopPercent < 0 || MaxStopPercent < MinStopPercent || MaxStopPercent is <= 0 or > 1000)
            throw new InvalidDataException("Check the minimum and maximum stop distances.");
        foreach (var v in new[] { MaxTotalRisk, MaxSymbolNotional, SimulatedCapital, DailyLossLimit })
            if (v is <= 0 or > 1_000_000_000m) throw new InvalidDataException("Cash limits and equity must be positive and no greater than 1,000,000,000.");
        if (SimulatedCapital is < 0.01m) throw new InvalidDataException("Margin equity must be at least 0.01.");
        if (MaxPositions is < 1 or > 100 || MaxLeverage is < 1 or > 200 || SignalMaxAgeSeconds is < 1 or > 3600)
            throw new InvalidDataException("Positions: 1–100; leverage: 1–200; signal age: 1–3600 seconds.");
        if (TradingDayStartUtc is null || !TimeSpan.TryParseExact(TradingDayStartUtc,@"hh\:mm",System.Globalization.CultureInfo.InvariantCulture,out _))
            throw new InvalidDataException("Trading day start must use HH:mm in UTC.");
        if (CountUnrealized && !DailyLossLimit.HasValue)
            throw new InvalidDataException("Set a daily loss limit to include unrealized P&L.");
        if (Symbols is null || Symbols.Length > 512 || Split(Symbols).Length == 0 ||
            Split(Symbols).Any(s => !Regex.IsMatch(s, @"\A[A-Z0-9]{3,20}\z")))
            throw new InvalidDataException("Enter allowed symbols in uppercase, separated by commas.");
        if (AgentActions is null || AgentActions.Length > 128 || Split(AgentActions).Any(a => a is not
            ("open" or "reserve" or "cancel" or "amend-stop" or "reduce" or "close")))
            throw new InvalidDataException("Unknown agent action.");
        if (BreachBehavior is not ("reject" or "resize" or "block"))
            throw new InvalidDataException("Select what happens when a limit is breached.");
    }
}

