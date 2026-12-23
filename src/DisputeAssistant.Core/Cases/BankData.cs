namespace DisputeAssistant.Core.Cases;

public enum EntryMode { Chip, Contactless, Online }

public enum DeliveryStatus { NotApplicable, Delivered, NoRecord }

public sealed record Transaction(
    string Id,
    string CustomerId,
    string Merchant,
    decimal Amount,
    DateTimeOffset At,
    EntryMode EntryMode,
    DeliveryStatus Delivery = DeliveryStatus.NotApplicable);

/// <summary>Read access to transactions, plus the only way to move money.</summary>
public interface IBankLedger
{
    /// <summary>Returns null if the transaction does not exist or belongs to someone else.</summary>
    Transaction? Find(string customerId, string transactionId);
    IReadOnlyList<Transaction> History(string customerId);
    bool IsRefunded(string transactionId);

    /// <summary>Refunds the full charge. Returns false if it was already refunded.</summary>
    bool TryRefund(Transaction transaction);
}

public sealed class InMemoryBankLedger(IEnumerable<Transaction> transactions, IEnumerable<string>? refunded = null) : IBankLedger
{
    private readonly Dictionary<string, Transaction> _transactions = transactions.ToDictionary(t => t.Id);
    private readonly HashSet<string> _refunded = [.. refunded ?? []];
    private readonly Lock _gate = new();

    public Transaction? Find(string customerId, string transactionId) =>
        _transactions.TryGetValue(transactionId, out var t) && t.CustomerId == customerId ? t : null;

    public IReadOnlyList<Transaction> History(string customerId) =>
        [.. _transactions.Values.Where(t => t.CustomerId == customerId).OrderByDescending(t => t.At)];

    public bool IsRefunded(string transactionId)
    {
        lock (_gate) { return _refunded.Contains(transactionId); }
    }

    public bool TryRefund(Transaction transaction)
    {
        lock (_gate) { return _refunded.Add(transaction.Id); }
    }
}
