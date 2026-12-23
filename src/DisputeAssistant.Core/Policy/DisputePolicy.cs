using DisputeAssistant.Core.Cases;

namespace DisputeAssistant.Core.Policy;

public enum Outcome { Refund, Deny, ManualReview }

public sealed record PolicyResult(Outcome Outcome, string RuleId, string Reason);

/// <summary>Facts the evidence agent looked up. Null means it never looked.</summary>
public sealed record Evidence
{
    public bool? AlreadyRefunded { get; init; }
    public int? SimilarCharges { get; init; }
    public int? EarlierPurchasesAtMerchant { get; init; }
    public DeliveryStatus? Delivery { get; init; }
}

/// <summary>
/// The money rules, in ordinary code so they can be read, tested and audited. No model can change
/// the result. Missing evidence always goes to a person instead of being guessed.
/// </summary>
public static class DisputePolicy
{
    public const int WindowInDays = 120;
    public const decimal AutoRecommendLimit = 500m;

    public static PolicyResult Evaluate(DisputeCategory category, Transaction transaction, Evidence evidence, DateTimeOffset now)
    {
        if (category == DisputeCategory.Unknown)
        {
            return new(Outcome.ManualReview, "R1", "The type of dispute is unclear.");
        }

        if (evidence.AlreadyRefunded is null)
        {
            return Missing("refund status");
        }

        if (evidence.AlreadyRefunded.Value)
        {
            return new(Outcome.Deny, "R2", "This charge has already been refunded.");
        }

        if (now - transaction.At > TimeSpan.FromDays(WindowInDays))
        {
            return new(Outcome.Deny, "R3", $"The charge is older than the {WindowInDays}-day dispute window.");
        }

        var result = category switch
        {
            DisputeCategory.DuplicateCharge => evidence.SimilarCharges switch
            {
                null => Missing("similar charges"),
                > 0 => new(Outcome.Refund, "R4", "The same merchant charged the same amount within 24 hours."),
                _ => new(Outcome.Deny, "R4", "No matching charge was found within 24 hours.")
            },
            DisputeCategory.Unauthorized => evidence.EarlierPurchasesAtMerchant switch
            {
                null => Missing("purchase history"),
                0 when transaction.EntryMode == EntryMode.Online =>
                    new(Outcome.Refund, "R5", "An online charge at a merchant this customer has never used before."),
                _ => new(Outcome.ManualReview, "R5", "The card was present, or the customer has used this merchant before.")
            },
            DisputeCategory.NotReceived => evidence.Delivery switch
            {
                null => Missing("delivery status"),
                DeliveryStatus.NoRecord => new(Outcome.Refund, "R6", "The merchant has no record of delivery."),
                DeliveryStatus.Delivered => new(Outcome.Deny, "R6", "The merchant has confirmed delivery."),
                _ => new(Outcome.ManualReview, "R6", "This purchase has no delivery to check.")
            },
            _ => throw new ArgumentOutOfRangeException(nameof(category))
        };

        return result.Outcome == Outcome.Refund && transaction.Amount > AutoRecommendLimit
            ? new(Outcome.ManualReview, "R7", $"The amount is above the ${AutoRecommendLimit:0} limit for a refund recommendation.")
            : result;
    }

    private static PolicyResult Missing(string what) =>
        new(Outcome.ManualReview, "R1", $"The evidence is incomplete: {what} was not checked.");
}
