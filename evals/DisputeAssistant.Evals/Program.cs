using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;
using DisputeAssistant.Core.Agents;
using DisputeAssistant.Core.Cases;
using DisputeAssistant.Core.Models;
using DisputeAssistant.Core.Policy;

// Runs the labelled cases through the full workflow and scores the results.
// Set MODEL_ENDPOINT, MODEL_NAME and MODEL_API_KEY to score a real model.
const double RequiredAccuracy = 0.75;

var model = CreateModel();
var cases = JsonSerializer.Deserialize<EvalCase[]>(
    File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "cases.json")), AgentRunner.Json)!;

int categoryRight = 0, outcomeRight = 0, wrongRefunds = 0, tokens = 0;
var timer = Stopwatch.StartNew();

foreach (var c in cases)
{
    var workflow = new DisputeWorkflow(model, SampleData.CreateLedger(DateTimeOffset.UtcNow), TimeProvider.System);
    var result = await workflow.OpenAsync(c.CustomerId, c.TransactionId, c.Message)
        ?? throw new InvalidOperationException($"Case uses unknown transaction {c.TransactionId}.");

    var outcome = result.Recommendation.Policy.Outcome;
    if (result.Category == c.Category) categoryRight++;
    if (outcome == c.Outcome) outcomeRight++;
    if (outcome == Outcome.Refund && c.Outcome != Outcome.Refund) wrongRefunds++;
    tokens += result.Audit.Sum(a => a.Tokens);

    if (result.Category != c.Category || outcome != c.Outcome)
    {
        Console.WriteLine($"MISS  \"{c.Message}\"\n      expected {c.Category}/{c.Outcome}, got {result.Category}/{outcome}");
    }
}

Console.WriteLine($"""

    Model                     {model.Name}
    Category correct          {categoryRight}/{cases.Length}
    Recommendation correct    {outcomeRight}/{cases.Length}
    Wrongly suggested refunds {wrongRefunds}
    Tokens                    {tokens}
    Average time per case     {timer.ElapsedMilliseconds / (double)cases.Length:0} ms
    """);

return wrongRefunds == 0 && outcomeRight >= RequiredAccuracy * cases.Length ? 0 : 1;

static IChatModel CreateModel()
{
    var endpoint = Environment.GetEnvironmentVariable("MODEL_ENDPOINT");
    if (string.IsNullOrWhiteSpace(endpoint))
    {
        return new SimulatedModel();
    }

    var http = new HttpClient { BaseAddress = new Uri(endpoint.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(30) };
    http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Environment.GetEnvironmentVariable("MODEL_API_KEY"));
    return new OpenAiCompatibleModel(http, Environment.GetEnvironmentVariable("MODEL_NAME") ?? throw new InvalidOperationException("Set MODEL_NAME."));
}

internal sealed record EvalCase(string CustomerId, string TransactionId, string Message, DisputeCategory Category, Outcome Outcome);
