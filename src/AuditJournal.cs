using System.Text;
using System.Text.Json;

sealed class AuditJournal : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly Lock sync = new();
    private readonly FileStream file;
    private readonly Dictionary<string, AuditEntry> byId = new(StringComparer.Ordinal);
    private const int RecentLimit = 50;
    private readonly Queue<AuditEntry> recent = new();
    private int passed;
    private bool unavailable;
    private readonly Portfolio portfolio = new();

    private void Remember(AuditEntry entry)
    {
        if (entry.PortfolioChange is not null) portfolio.Apply(entry.PortfolioChange);
        if (entry.Decision.Outcome == "pass") passed++;
        if (recent.Count == RecentLimit) recent.Dequeue();
        recent.Enqueue(entry);
    }

    public JournalView ReadView()
    {
        lock (sync)
            return new(!unavailable, byId.Count, passed, byId.Count - passed, recent.Reverse().ToArray(), portfolio.Items.Values.ToArray(), portfolio.ReservedRisk, portfolio.Realized.ToArray(), portfolio.LockedAt, portfolio.EntriesPaused);
    }

    public AuditJournal(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
        try
        {
            // A torn journal must not silently reset previously used request IDs.
            if (file.Length > 0)
            {
                file.Seek(-1, SeekOrigin.End);
                if (file.ReadByte() != (byte)'\n') throw new InvalidDataException("Incomplete audit record.");
                file.Position = 0;
                using var reader = new StreamReader(file, new UTF8Encoding(false, true), leaveOpen: true);
                while (reader.ReadLine() is { } line)
                {
                    var entry = JsonSerializer.Deserialize<AuditEntry>(line, Json);
                    if (entry?.Proposal is null || entry.Decision is null ||
                        entry.Decision.Mode != "replay" || entry.Decision.Outcome is not ("pass" or "reject") ||
                        (entry.Decision.Outcome == "pass") != (entry.ExchangeReceipt is not null) ||
                        (entry.ExchangeReceipt is not null && (entry.ExchangeReceipt.Venue != "replay-exchange" ||
                            entry.ExchangeReceipt.Status != "simulated_submission" ||
                            !Guid.TryParseExact(entry.ExchangeReceipt.SubmissionId, "N", out _))) ||
                        !Policy.ValidId(entry.Proposal.RequestId) ||
                        !byId.TryAdd(entry.Proposal.RequestId!, entry))
                        throw new InvalidDataException("Invalid or repeated audit record.");
                    Remember(entry);
                }
            }
            file.Position = file.Length;
        }
        catch { file.Dispose(); throw; }
    }

    public (string Status, AuditEntry? Entry) Record(Proposal proposal, bool isOperator, Func<Portfolio, AuditEntry> decideAndPrepare)
    {
        lock (sync)
        {
            if (unavailable) return ("unavailable", null);
            var id = proposal.RequestId!;
            if (byId.TryGetValue(id, out var previous))
                return previous.Proposal == proposal && previous.Operator == isOperator ? ("duplicate", previous) : ("conflict", null);

            // The simulator has no external side effects. The durable write is the
            // sole commit of both the outcome and its simulated submission.
            var entry = decideAndPrepare(portfolio);
            try
            {
                byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(entry, Json) + "\n");
                file.Write(bytes);
                file.Flush(flushToDisk: true);
            }
            catch (IOException) { unavailable = true; return ("unavailable", null); }
            catch (UnauthorizedAccessException) { unavailable = true; return ("unavailable", null); }
            byId.Add(id, entry);
            Remember(entry);
            return ("recorded", entry);
        }
    }

    public void Dispose() => file.Dispose();
}

sealed record JournalView(bool Available, int Total, int Passed, int Rejected, AuditEntry[] Recent, Holding[] Holdings, decimal ReservedRisk, Realized[] Realized, DateTimeOffset? LockedAt, bool EntriesPaused);
