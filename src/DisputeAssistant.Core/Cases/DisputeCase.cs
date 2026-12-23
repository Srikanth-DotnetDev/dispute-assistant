using DisputeAssistant.Core.Policy;

namespace DisputeAssistant.Core.Cases;

public enum DisputeCategory { Unknown, Unauthorized, DuplicateCharge, NotReceived }

public enum CaseStatus { AwaitingApproval, Refunded, Denied }

public sealed record AuditEntry(DateTimeOffset At, string Actor, string Action, string Detail, int Tokens = 0);

public sealed record HumanDecision(bool ApproveRefund, string DecidedBy, string Reason, DateTimeOffset At);

/// <summary>What the agents and rules concluded. A person still has to act on it.</summary>
public sealed record Recommendation(PolicyResult Policy, string Explanation, bool WrittenByAgent);

public sealed class DisputeCase
{
    private readonly Lock _gate = new();
    private readonly List<AuditEntry> _audit = [];

    public DisputeCase(Transaction transaction, string message, DisputeCategory category, Recommendation recommendation, IEnumerable<AuditEntry> audit)
    {
        Transaction = transaction;
        Message = message;
        Category = category;
        Recommendation = recommendation;
        _audit.AddRange(audit);
    }

    public Guid Id { get; } = Guid.NewGuid();
    public Transaction Transaction { get; }
    public string Message { get; }
    public DisputeCategory Category { get; }
    public Recommendation Recommendation { get; }
    public CaseStatus Status { get; private set; } = CaseStatus.AwaitingApproval;
    public HumanDecision? Decision { get; private set; }

    public IReadOnlyList<AuditEntry> Audit
    {
        get { lock (_gate) { return [.. _audit]; } }
    }

    /// <summary>
    /// The only path to a refund. It needs a named person and a reason, works once per case, and
    /// always refunds the ledger amount, never a figure from the customer or a model.
    /// </summary>
    public void Decide(HumanDecision decision, IBankLedger ledger)
    {
        if (string.IsNullOrWhiteSpace(decision.DecidedBy) || string.IsNullOrWhiteSpace(decision.Reason))
        {
            throw new ArgumentException("A decision needs a name and a reason.");
        }

        lock (_gate)
        {
            if (Status != CaseStatus.AwaitingApproval)
            {
                throw new InvalidOperationException("This case has already been decided.");
            }

            if (decision.ApproveRefund && !ledger.TryRefund(Transaction))
            {
                throw new InvalidOperationException("This charge has already been refunded.");
            }

            Status = decision.ApproveRefund ? CaseStatus.Refunded : CaseStatus.Denied;
            Decision = decision;
            _audit.Add(new AuditEntry(decision.At, decision.DecidedBy, Status.ToString(), decision.Reason));
        }
    }
}
