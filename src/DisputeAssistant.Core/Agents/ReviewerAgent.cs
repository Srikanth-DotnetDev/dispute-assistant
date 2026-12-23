using System.Globalization;
using System.Text.RegularExpressions;
using DisputeAssistant.Core.Cases;
using DisputeAssistant.Core.Policy;

namespace DisputeAssistant.Core.Agents;

/// <summary>
/// Explains the policy result to the bank employee. Its draft is dropped if it changes the
/// outcome, cites another rule or mentions an unknown amount.
/// </summary>
public static partial class ReviewerAgent
{
    private const string Instructions = """
        You explain a dispute recommendation to a bank employee who will make the final decision.
        The input is JSON. The policy result is final: do not change the outcome or cite another rule.
        Use only the facts given. Two or three plain sentences.
        Reply with JSON: {"outcome": "...", "ruleId": "...", "explanation": "..."}
        """;

    private sealed record Reply(Outcome? Outcome, string? RuleId, string? Explanation);

    public static async Task<Recommendation> RunAsync(AgentRunner runner, Transaction transaction, DisputeCategory category,
        Evidence evidence, PolicyResult policy, CancellationToken cancellationToken)
    {
        var input = new { category, transaction.Merchant, transaction.Amount, transaction.EntryMode, evidence, policy };
        var reply = await runner.AskAsync<Reply>("Reviewer", Instructions, input, r => FindProblem(r, policy, transaction), cancellationToken);
        return reply is null
            ? new Recommendation(policy, policy.Reason, WrittenByAgent: false)
            : new Recommendation(policy, reply.Explanation!, WrittenByAgent: true);
    }

    private static string? FindProblem(Reply reply, PolicyResult policy, Transaction transaction)
    {
        if (reply.Outcome != policy.Outcome)
        {
            return "The draft changed the policy outcome.";
        }

        if (reply.RuleId != policy.RuleId)
        {
            return "The draft cited a different rule.";
        }

        if (string.IsNullOrWhiteSpace(reply.Explanation) || reply.Explanation.Length > 1000)
        {
            return "The explanation was missing or too long.";
        }

        var amounts = DollarAmount().Matches(reply.Explanation)
            .Select(m => decimal.Parse(m.Groups[1].Value.Replace(",", ""), CultureInfo.InvariantCulture));
        return amounts.Any(a => a != transaction.Amount && a != DisputePolicy.AutoRecommendLimit)
            ? "The draft mentioned an amount that is not in the case."
            : null;
    }

    [GeneratedRegex(@"\$\s?(\d[\d,]*(?:\.\d+)?)")]
    private static partial Regex DollarAmount();
}
