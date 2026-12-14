using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DexterRiskGate.Shared;

internal sealed record RiskLimits(
    [property: JsonRequired] decimal MaxNotional,
    [property: JsonRequired] decimal MaxStopDistanceRisk,
    [property: JsonRequired] int MaxSnapshotAgeSeconds,
    [property: JsonRequired] bool RequireLiquidity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? ReplayEquity = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? MaxRiskPerTradePercent = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AdvancedRisk? Advanced = null)
{
    public static RiskLimits Default { get; } = new(500m, 5m, 3, true);
    [JsonIgnore]
    public string Version => this == Default ? "demo-v1" : "demo-v1-" +
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(this, RiskPolicyFile.Json)).AsSpan(0, 8));

    [JsonIgnore]
    public decimal? PerTradeBudget => ReplayEquity * MaxRiskPerTradePercent / 100m;

    public void Validate()
    {
        Advanced?.Validate();
        if (MaxNotional is <= 0 or > 1_000_000_000m) throw new InvalidDataException("Maximum notional must be greater than 0 and no greater than 1,000,000,000.");
        if (MaxStopDistanceRisk <= 0 || MaxStopDistanceRisk > MaxNotional) throw new InvalidDataException("Risk to stop must be greater than 0 and no greater than maximum notional.");
        if (ReplayEquity.HasValue != MaxRiskPerTradePercent.HasValue)
            throw new InvalidDataException("Fill in both per-trade risk fields or leave both blank.");
        if (ReplayEquity is < 0.01m or > 1_000_000_000m)
            throw new InvalidDataException("Simulated equity must be between 0.01 and 1,000,000,000.");
        if (MaxRiskPerTradePercent is < 0.0001m or > 100m)
            throw new InvalidDataException("Risk per trade must be between 0.0001% and 100%.");
        if (MaxSnapshotAgeSeconds is < 1 or > 300) throw new InvalidDataException("Snapshot age must be a whole number between 1 and 300 seconds.");
    }
}

internal static class RiskPolicyFile
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false
    };
    public static RiskLimits Read(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (file.Length is < 2 or > 8192) throw new InvalidDataException("The policy file size is outside the allowed range.");
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        if (file.ReadByte() != -1) throw new InvalidDataException("The policy file changed while being read.");
        var limits = JsonSerializer.Deserialize<RiskLimits>(bytes, Json) ?? throw new InvalidDataException("The policy file is empty.");
        limits.Validate();
        return limits;
    }
    public static void Save(string path, RiskLimits limits)
    {
        limits.Validate();
        var directory = Path.GetDirectoryName(path) ?? throw new InvalidDataException("The policy directory is missing.");
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, ".risk-policy-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(output, limits, new JsonSerializerOptions(Json) { WriteIndented = true });
                output.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

