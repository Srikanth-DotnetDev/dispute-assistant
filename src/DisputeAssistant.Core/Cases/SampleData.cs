namespace DisputeAssistant.Core.Cases;

/// <summary>Invented customers, merchants and charges. Dates are relative, so the demo never goes stale.</summary>
public static class SampleData
{
    public static InMemoryBankLedger CreateLedger(DateTimeOffset now)
    {
        Transaction T(string id, string customer, string merchant, decimal amount, double daysAgo, EntryMode mode,
            DeliveryStatus delivery = DeliveryStatus.NotApplicable) =>
            new(id, customer, merchant, amount, now.AddDays(-daysAgo), mode, delivery);

        return new InMemoryBankLedger(
        [
            T("T100", "maya", "Harbor Coffee", 18.40m, 3, EntryMode.Contactless),
            T("T101", "maya", "Harbor Coffee", 18.40m, 3.01, EntryMode.Contactless),
            T("T102", "maya", "Harbor Coffee", 6.25m, 12, EntryMode.Contactless),
            T("T103", "maya", "Pixel Bazaar", 240.00m, 5, EntryMode.Online),
            T("T104", "maya", "Lumen Lamps", 89.99m, 30, EntryMode.Online, DeliveryStatus.NoRecord),
            T("T105", "maya", "Trailhead Boots", 135.00m, 25, EntryMode.Online, DeliveryStatus.Delivered),
            T("T106", "maya", "Skyline Travel", 1450.00m, 8, EntryMode.Online),
            T("T107", "maya", "Corner Pharmacy", 32.10m, 2, EntryMode.Chip),
            T("T108", "maya", "Old Town Books", 27.50m, 200, EntryMode.Online, DeliveryStatus.NoRecord),
            T("T109", "maya", "Fern Florist", 54.00m, 15, EntryMode.Online, DeliveryStatus.NoRecord),
            T("T200", "leo", "Streamly", 15.99m, 4, EntryMode.Online),
            T("T201", "leo", "Streamly", 15.99m, 34, EntryMode.Online)
        ],
        refunded: ["T109"]);
    }
}
