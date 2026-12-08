namespace LARGA.Dispatch.Services;

public static class VehicleCatalog
{
    private static readonly string[] Models =
    [
        "Toyota Vios", "Toyota Innova", "Toyota Avanza", "Toyota Wigo",
        "Nissan Almera", "Honda City", "Hyundai Accent",
        "Mitsubishi Mirage G4", "Suzuki Dzire", "Kia Soluto"
    ];

    // Matches the start of the full name or of any word: "T", "Toy", "Vi"
    public static IEnumerable<string> Search(string? text)
    {
        var term = text?.Trim() ?? "";
        if (term.Length == 0) return [];

        return Models
            .Where(m => m.StartsWith(term, StringComparison.OrdinalIgnoreCase)
                     || m.Contains(" " + term, StringComparison.OrdinalIgnoreCase))
            .OrderBy(m => m);
    }
}
