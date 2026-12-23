using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using DisputeAssistant.Core.Agents;
using DisputeAssistant.Core.Cases;
using DisputeAssistant.Core.Models;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false)));
builder.Services.AddProblemDetails();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IBankLedger>(SampleData.CreateLedger(DateTimeOffset.UtcNow));
builder.Services.AddSingleton<ConcurrentDictionary<Guid, DisputeCase>>();
builder.Services.AddSingleton<DisputeWorkflow>();

// With no endpoint configured, the app runs on the free simulated model.
var endpoint = builder.Configuration["Model:Endpoint"];
if (string.IsNullOrWhiteSpace(endpoint))
{
    builder.Services.AddSingleton<IChatModel, SimulatedModel>();
}
else
{
    var name = builder.Configuration["Model:Name"] ?? throw new InvalidOperationException("Set Model:Name.");
    var key = builder.Configuration["Model:ApiKey"] ?? throw new InvalidOperationException("Set Model:ApiKey.");
    var http = new HttpClient { BaseAddress = new Uri(endpoint.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(30) };
    http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
    builder.Services.AddSingleton<IChatModel>(new OpenAiCompatibleModel(http, name));
}

var app = builder.Build();

app.UseExceptionHandler();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapGet("/api/model", (IChatModel model) => new { model.Name });
app.MapGet("/api/customers/{customerId}/transactions", (string customerId, IBankLedger ledger) => ledger.History(customerId));

var disputes = app.MapGroup("/api/disputes");

disputes.MapGet("", (ConcurrentDictionary<Guid, DisputeCase> cases) =>
    cases.Values.OrderByDescending(c => c.Audit[0].At));

disputes.MapGet("/{id:guid}", (Guid id, ConcurrentDictionary<Guid, DisputeCase> cases) =>
    cases.TryGetValue(id, out var found) ? Results.Ok(found) : Results.NotFound());

disputes.MapPost("", async (OpenDispute request, DisputeWorkflow workflow, ConcurrentDictionary<Guid, DisputeCase> cases, CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.CustomerId) || string.IsNullOrWhiteSpace(request.TransactionId))
    {
        return Results.Problem("A customer and a transaction are required.", statusCode: 400);
    }

    if (string.IsNullOrWhiteSpace(request.Message) || request.Message.Length > 2000)
    {
        return Results.Problem("Describe the problem in 1 to 2,000 characters.", statusCode: 400);
    }

    var opened = await workflow.OpenAsync(request.CustomerId, request.TransactionId, request.Message, cancellationToken);
    if (opened is null)
    {
        return Results.Problem("This customer has no such transaction.", statusCode: 404);
    }

    cases[opened.Id] = opened;
    return Results.Created($"/api/disputes/{opened.Id}", opened);
});

disputes.MapPost("/{id:guid}/decision", (Guid id, Decide request, IBankLedger ledger, TimeProvider clock, ConcurrentDictionary<Guid, DisputeCase> cases) =>
{
    if (!cases.TryGetValue(id, out var found))
    {
        return Results.NotFound();
    }

    try
    {
        found.Decide(new HumanDecision(request.ApproveRefund, request.DecidedBy, request.Reason, clock.GetUtcNow()), ledger);
        return Results.Ok(found);
    }
    catch (ArgumentException ex)
    {
        return Results.Problem(ex.Message, statusCode: 400);
    }
    catch (InvalidOperationException ex)
    {
        return Results.Problem(ex.Message, statusCode: 409);
    }
});

app.Run();

public sealed record OpenDispute(string CustomerId, string TransactionId, string Message);
public sealed record Decide(bool ApproveRefund, string DecidedBy, string Reason);

public partial class Program;
