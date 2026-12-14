using System.Security.Cryptography;
using DexterRiskGate.Shared;
using System.Text.Json;

sealed record ExchangeReceipt(string Venue, string SubmissionId, string Status);

interface IReplayExchange
{
    (Replay Dataset, string Hash) ReadReplay();
    // Only creates a receipt. No state changes outside the connector's journal.
    ExchangeReceipt PrepareSimulatedSubmission();
}

sealed class ReplayExchange(string replayPath) : IReplayExchange
{
    public (Replay Dataset, string Hash) ReadReplay()
    {
        var bytes = File.ReadAllBytes(replayPath);
        var data = JsonSerializer.Deserialize<Replay>(bytes, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidDataException("Replay dataset is empty.");
        return (data, Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }

    public ExchangeReceipt PrepareSimulatedSubmission() =>
        new("replay-exchange", Guid.NewGuid().ToString("N"), "simulated_submission");
}

sealed class SafeOrderConnector
{
    private readonly AuditJournal journal;
    private readonly IReplayExchange exchange;
    private readonly Policy riskManager;
    private readonly string? policyPath;

    public SafeOrderConnector(AuditJournal journal, IReplayExchange exchange, string? policyPath)
    {
        this.journal = journal;
        this.exchange = exchange;
        this.policyPath = policyPath;
        var (data, hash) = exchange.ReadReplay();
        riskManager = new Policy(data, hash);
    }

    public RiskLimits? ReadLimits()
    {
        if (policyPath is null) return RiskLimits.Default;
        try { return RiskPolicyFile.Read(policyPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            return null;
        }
    }

    public object ReplayView() => riskManager.ReplayView();
    public object? DemoMarket(string id) => riskManager.ReadDemoMarket(id);

    public object DashboardRisk(JournalView view,RiskLimits? limits) => riskManager.DashboardRisk(view,limits,DateTimeOffset.UtcNow);

    public (string Status, AuditEntry? Entry) Submit(Proposal proposal, bool isOperator) =>
        journal.Record(proposal, isOperator, portfolio =>
        {
            var now = DateTimeOffset.UtcNow;
            var limits = ReadLimits();
            PortfolioChange? change = null;
            Decision decision;
            if (isOperator && proposal.Action is ("pause-entries" or "resume-entries" or "flatten-portfolio"))
                (decision,change)=riskManager.EvaluateControl(proposal,limits,portfolio,now);
            else if (limits?.Advanced is not null)
                (decision, change) = riskManager.EvaluateAdvanced(proposal, limits, portfolio, now, isOperator);
            else
            {
                decision = riskManager.Evaluate(proposal, limits);
                if (portfolio.EntriesPaused && proposal.Action is (null or "open" or "reserve" or "fill"))
                    decision=decision with {Outcome="reject",Reason="operator_paused",Checks=[]};
                else if (limits is not null && (proposal.Action is not (null or "open") || portfolio.Items.Count != 0))
                    decision = decision with { Outcome = "reject", Reason = "advanced_required" };
            }
            var receipt = decision.Outcome == "pass" ? exchange.PrepareSimulatedSubmission() : null;
            return new AuditEntry(now, proposal, decision, receipt, change, isOperator);
        });
}
