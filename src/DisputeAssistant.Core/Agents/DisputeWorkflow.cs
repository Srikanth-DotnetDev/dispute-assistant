using DisputeAssistant.Core.Cases;
using DisputeAssistant.Core.Models;
using DisputeAssistant.Core.Policy;

namespace DisputeAssistant.Core.Agents;

/// <summary>Intake, evidence, policy, review. It ends with a case that waits for a person.</summary>
public sealed class DisputeWorkflow(IChatModel model, IBankLedger ledger, TimeProvider clock)
{
    /// <returns>The new case, or null if this customer has no such transaction.</returns>
    public async Task<DisputeCase?> OpenAsync(string customerId, string transactionId, string message, CancellationToken cancellationToken = default)
    {
        var transaction = ledger.Find(customerId, transactionId);
        if (transaction is null)
        {
            return null;
        }

        var audit = new List<AuditEntry>();
        var runner = new AgentRunner(model, clock, audit);

        var category = await IntakeAgent.RunAsync(runner, message, cancellationToken);
        var evidence = await EvidenceAgent.RunAsync(runner, ledger, transaction, category, cancellationToken);

        var policy = DisputePolicy.Evaluate(category, transaction, evidence, clock.GetUtcNow());
        runner.Log("Policy", $"{policy.RuleId}: {policy.Outcome}", policy.Reason);

        var recommendation = await ReviewerAgent.RunAsync(runner, transaction, category, evidence, policy, cancellationToken);
        return new DisputeCase(transaction, message, category, recommendation, audit);
    }
}
