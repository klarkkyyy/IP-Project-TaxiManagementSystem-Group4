namespace LARGA.Dispatch.Services;

public static class VehicleCatalog
{
    private static readonly string[] Models =
    [
        // Toyota
        "Toyota Vios", "Toyota Wigo", "Toyota Avanza", "Toyota Innova", "Toyota Hiace",
        "Toyota Corolla Altis", "Toyota Rush", "Toyota Veloz",
        // Mitsubishi
        "Mitsubishi Mirage", "Mitsubishi Mirage G4", "Mitsubishi Xpander", "Mitsubishi Adventure",
        // Nissan
        "Nissan Almera", "Nissan Livina", "Nissan Urvan",
        // Honda
        "Honda City", "Honda Brio", "Honda BR-V",
        // Hyundai
        "Hyundai Accent", "Hyundai Reina", "Hyundai Eon", "Hyundai Stargazer",
        // Suzuki
        "Suzuki Dzire", "Suzuki Ertiga", "Suzuki Celerio",
        // Kia
        "Kia Soluto", "Kia Rio",
        // Others
        "MG 5", "BYD Dolphin"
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
