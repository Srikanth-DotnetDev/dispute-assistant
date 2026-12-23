using System.Text.Json;

namespace DisputeAssistant.Core.Models;

/// <summary>
/// A free, offline stand-in for an AI model. It uses keywords and fixed steps, so it shows how the
/// system behaves but says nothing about how well a real model would do.
/// </summary>
public sealed class SimulatedModel : IChatModel
{
    public string Name => "simulated";

    public Task<ChatReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken)
    {
        using var input = JsonDocument.Parse(request.Input);
        object reply = request.Agent switch
        {
            "Intake" => Classify(input.RootElement.GetProperty("customerMessage").GetString()!),
            "Evidence" => ChooseTool(input.RootElement),
            "Reviewer" => Draft(input.RootElement),
            _ => throw new ModelException($"No simulation for agent {request.Agent}.")
        };
        return Task.FromResult(new ChatReply(JsonSerializer.Serialize(reply), 0));
    }

    private static object Classify(string message)
    {
        bool Has(params string[] words) => words.Any(w => message.Contains(w, StringComparison.OrdinalIgnoreCase));

        var category =
            Has("twice", "duplicate", "two times", "double") ? "DuplicateCharge" :
            Has("never arrived", "not arrived", "didn't arrive", "never received", "not received", "never came") ? "NotReceived" :
            Has("didn't make", "did not make", "don't recognize", "don't recognise", "wasn't me", "stolen", "fraud") ? "Unauthorized" :
            "Unknown";
        return new { category, summary = message.Length <= 140 ? message : message[..137] + "..." };
    }

    private static object ChooseTool(JsonElement input)
    {
        var used = input.GetProperty("findings").EnumerateObject().Select(p => p.Name).ToHashSet();
        var plan = new List<string> { "check_refund_status" };
        switch (input.GetProperty("category").GetString())
        {
            case "DuplicateCharge": plan.Add("find_similar_charges"); break;
            case "Unauthorized": plan.Add("count_earlier_purchases"); break;
            case "NotReceived": plan.Add("check_delivery"); break;
        }
        return new { tool = plan.FirstOrDefault(t => !used.Contains(t)) ?? "done" };
    }

    private static object Draft(JsonElement input)
    {
        var policy = input.GetProperty("policy");
        var outcome = policy.GetProperty("outcome").GetString();
        var advice = outcome switch
        {
            "Refund" => "I recommend a refund.",
            "Deny" => "I recommend denying this dispute.",
            _ => "This case needs a closer look before anyone decides."
        };
        return new { outcome, ruleId = policy.GetProperty("ruleId").GetString(), explanation = $"{advice} {policy.GetProperty("reason").GetString()}" };
    }
}
