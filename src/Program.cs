using System.Security.Cryptography;

var builder = WebApplication.CreateBuilder(args);
var operatorFile = Environment.GetEnvironmentVariable("RISKGATE_OPERATOR");
byte[]? operatorSecret = null;
if (!string.IsNullOrEmpty(operatorFile))
{
    operatorSecret = Convert.FromHexString(File.ReadAllText(operatorFile).Trim());
    if (operatorSecret.Length != 32) throw new InvalidDataException("Invalid local operator token.");
}
bool IsOperator(HttpContext c)
{
    var value = c.Request.Headers["X-RiskGate-Operator"].ToString();
    if (operatorSecret is null || value.Length != 64) return false;
    try { return CryptographicOperations.FixedTimeEquals(operatorSecret, Convert.FromHexString(value)); }
    catch (FormatException) { return false; }
}
var port = 5077;
if (Environment.GetEnvironmentVariable("RISKGATE_PORT") is { } rawPort &&
    (!int.TryParse(rawPort, out port) || port is < 1024 or > 65535))
    throw new InvalidOperationException("RISKGATE_PORT must be 1024–65535.");
builder.WebHost.ConfigureKestrel(k =>
{
    k.ListenLocalhost(port);
    k.Limits.MaxRequestBodySize = 4096;
});
var replayPath = Environment.GetEnvironmentVariable("RISKGATE_REPLAY")
    ?? Path.Combine(AppContext.BaseDirectory, "replay.json");
var journalPath = Path.GetFullPath(Environment.GetEnvironmentVariable("RISKGATE_JOURNAL") ?? "data/audit.jsonl");
using var journal = new AuditJournal(journalPath);
var connector = new SafeOrderConnector(journal, new ReplayExchange(replayPath), Environment.GetEnvironmentVariable("RISKGATE_POLICY"));

var app = builder.Build();
app.Use(async (context, next) =>
{
    if (!string.Equals(context.Request.Host.Host, "localhost", StringComparison.OrdinalIgnoreCase) &&
        context.Request.Host.Host is not ("127.0.0.1" or "[::1]" or "::1"))
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }
    context.Response.Headers["Content-Security-Policy"] =
        "default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self'; base-uri 'none'; frame-ancestors 'none'";
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Cache-Control"] = "no-store";
    await next(context);
});
var dashboardRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
app.MapGet("/", () => Results.File(Path.Combine(dashboardRoot, "index.html"), "text/html; charset=utf-8"));
app.MapGet("/dashboard.css", () => Results.File(Path.Combine(dashboardRoot, "dashboard.css"), "text/css; charset=utf-8"));
app.MapGet("/dashboard.js", () => Results.File(Path.Combine(dashboardRoot, "dashboard.js"), "application/javascript; charset=utf-8"));
app.MapGet("/v1/dashboard", () =>
{
    var view = journal.ReadView();
    var limits = connector.ReadLimits();
    return Results.Ok(new { mode = "replay", policyVersion = limits?.Version ?? "unavailable", policyAvailable = limits is not null,
        journalAvailable = view.Available, view.Total, view.Passed, view.Rejected, view.Recent, view.Holdings, view.ReservedRisk, advanced = limits?.Advanced is not null, risk = connector.DashboardRisk(view,limits) });
});
app.MapGet("/v1/replay", () => Results.Ok(connector.ReplayView()));
app.MapGet("/v1/replay/market/{id}", IResult (string id) =>
    Policy.ValidId(id) && connector.DemoMarket(id) is { } market ? Results.Ok(market) : Results.NotFound());
app.MapGet("/health", () =>
{
    var limits = connector.ReadLimits();
    return Results.Ok(new { mode = "replay", policyVersion = limits?.Version ?? "unavailable", policyAvailable = limits is not null });
});
app.MapPost("/v1/orders", IResult (Proposal p, HttpContext context) =>
{
    if (!Policy.ValidId(p.RequestId)) return Results.BadRequest(new { error = "invalid_request_id" });
    var isOperator=IsOperator(context);
    if(!isOperator && p.Action is ("pause-entries" or "resume-entries" or "flatten-portfolio"))
        return Results.StatusCode(403);
    var (status, entry) = connector.Submit(p,isOperator);
    return status switch
    {
        "conflict" => Results.Conflict(new { error = "request_id_conflict" }),
        "unavailable" => Results.Json(new { error = "audit_unavailable" }, statusCode: 503),
        _ => Results.Ok(new { requestId = p.RequestId, duplicate = status == "duplicate", entry!.Decision, entry.ExchangeReceipt })
    };
});
app.Run();
