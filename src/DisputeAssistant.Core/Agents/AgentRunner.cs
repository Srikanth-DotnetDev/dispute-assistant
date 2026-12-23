using System.Text.Json;
using System.Text.Json.Serialization;
using DisputeAssistant.Core.Cases;
using DisputeAssistant.Core.Models;

namespace DisputeAssistant.Core.Agents;

/// <summary>Asks the model for JSON, checks it, retries once, and writes every step to the audit log.</summary>
public sealed class AgentRunner(IChatModel model, TimeProvider clock, List<AuditEntry> audit)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    /// <returns>The parsed reply, or null if the model failed twice.</returns>
    public async Task<T?> AskAsync<T>(string agent, string instructions, object input, Func<T, string?> findProblem,
        CancellationToken cancellationToken) where T : class
    {
        var request = new ChatRequest(agent, instructions, JsonSerializer.Serialize(input, Json));
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            string problem;
            var tokens = 0;
            try
            {
                var reply = await model.CompleteAsync(request, cancellationToken);
                tokens = reply.Tokens;
                var value = JsonSerializer.Deserialize<T>(reply.Text, Json);
                problem = value is null ? "The reply was empty." : findProblem(value) ?? "";
                if (problem.Length == 0)
                {
                    Log(agent, "Replied", reply.Text, tokens);
                    return value;
                }
            }
            catch (JsonException)
            {
                problem = "The reply was not in the expected format.";
            }
            catch (ModelException ex)
            {
                problem = ex.Message;
            }

            Log(agent, "Reply rejected", problem, tokens);
        }

        return null;
    }

    public void Log(string actor, string action, string detail, int tokens = 0) =>
        audit.Add(new AuditEntry(clock.GetUtcNow(), actor, action, detail, tokens));
}
