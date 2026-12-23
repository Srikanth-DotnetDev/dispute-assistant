using DisputeAssistant.Core.Cases;
using DisputeAssistant.Core.Policy;

namespace DisputeAssistant.Core.Agents;

/// <summary>
/// Chooses which records to look up, one tool at a time. The tools take no arguments: each is
/// already tied to this customer and charge, so the model cannot reach anyone else's data.
/// </summary>
public static class EvidenceAgent
{
    private const int MaxSteps = 6;

    private const string Instructions = """
        You gather evidence for a card dispute. The input is JSON with the category and the findings so far.
        Choose the next lookup that matters for this category, or "done" when you have enough.
        Always check refund status. Never repeat a lookup.
        Reply with JSON: {"tool": "..."}
        tool is one of: check_refund_status, find_similar_charges, count_earlier_purchases, check_delivery, done
        """;

    private sealed record Reply(string? Tool);

    public static async Task<Evidence> RunAsync(AgentRunner runner, IBankLedger ledger, Transaction transaction,
        DisputeCategory category, CancellationToken cancellationToken)
    {
        var evidence = new Evidence();
        var findings = new Dictionary<string, object>();

        for (var step = 0; step < MaxSteps; step++)
        {
            var reply = await runner.AskAsync<Reply>("Evidence", Instructions, new { category, findings },
                r => r.Tool is "done" or "check_refund_status" or "find_similar_charges" or "count_earlier_purchases" or "check_delivery"
                    ? null : "That tool does not exist.", cancellationToken);
            if (reply?.Tool is null or "done")
            {
                break;
            }

            object finding;
            switch (reply.Tool)
            {
                case "check_refund_status":
                    evidence = evidence with { AlreadyRefunded = ledger.IsRefunded(transaction.Id) };
                    finding = evidence.AlreadyRefunded;
                    break;
                case "find_similar_charges":
                    evidence = evidence with { SimilarCharges = CountSimilar(ledger, transaction) };
                    finding = evidence.SimilarCharges;
                    break;
                case "count_earlier_purchases":
                    evidence = evidence with { EarlierPurchasesAtMerchant = CountEarlier(ledger, transaction) };
                    finding = evidence.EarlierPurchasesAtMerchant;
                    break;
                default:
                    evidence = evidence with { Delivery = transaction.Delivery };
                    finding = evidence.Delivery;
                    break;
            }

            findings[reply.Tool] = finding;
            runner.Log("Ledger", reply.Tool, $"{finding}");
        }

        return evidence;
    }

    private static int CountSimilar(IBankLedger ledger, Transaction t) => ledger.History(t.CustomerId).Count(other =>
        other.Id != t.Id && other.Merchant == t.Merchant && other.Amount == t.Amount
        && (other.At - t.At).Duration() <= TimeSpan.FromHours(24) && !ledger.IsRefunded(other.Id));

    private static int CountEarlier(IBankLedger ledger, Transaction t) =>
        ledger.History(t.CustomerId).Count(other => other.Merchant == t.Merchant && other.At < t.At);
}
