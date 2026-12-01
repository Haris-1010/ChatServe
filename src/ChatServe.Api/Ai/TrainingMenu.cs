using System.Globalization;
using System.Text.RegularExpressions;
using ChatServe.Api.Data;

namespace ChatServe.Api.Ai;

internal static partial class TrainingMenu
{
    internal sealed record Entry(string Category, string Name, decimal Price);

    public static IReadOnlyList<Entry> ReadAdditionalItems(Restaurant restaurant)
    {
        if (string.IsNullOrWhiteSpace(restaurant.TrainingExamples)) return [];

        var entries = new List<Entry>();
        var category = BusinessTerms.For(restaurant.BusinessType).MenuTitle;
        var needsItem = false;
        foreach (var raw in restaurant.TrainingExamples.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim('*', '#', ' ', '-');
            var match = PriceLine().Match(line);
            if (match.Success)
            {
                var currency = match.Groups["currency"].Value.TrimEnd('.');
                if (!CurrencyMatches(currency, restaurant.Currency) || !decimal.TryParse(match.Groups["price"].Value,
                        NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var price))
                    return [];

                entries.Add(new(category, match.Groups["name"].Value.Trim(), price));
                needsItem = false;
            }
            else if (Heading().IsMatch(line.TrimEnd(':')) && (!needsItem || entries.Count == 0))
            {
                category = line.TrimEnd(':');
                needsItem = true;
            }
            else
            {
                // A conversation can contain old prices. Read standalone catalogs only.
                return [];
            }
        }

        if (needsItem) return [];
        var existingNames = restaurant.MenuItems.Select(item => item.Name.Trim())
            .Concat(restaurant.Deals.Select(deal => deal.Name.Trim())).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return entries.Where(entry => !existingNames.Contains(entry.Name))
            .GroupBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Select(entry => entry.Price).Distinct().Count() == 1)
            .Select(group => group.First()).ToArray();
    }

    private static bool CurrencyMatches(string shown, string configured)
    {
        static string Normalize(string value) => value.Trim().TrimEnd('.').ToUpperInvariant() switch
        {
            "RS" or "₨" => "PKR",
            var other => other,
        };
        return Normalize(shown) == Normalize(configured);
    }

    [GeneratedRegex(@"^(?<name>[\p{L}\p{N}][^:<>]{0,99}?):\s*(?<currency>[a-z]{2,3}\.?|₨)\s*(?<price>(?:\d{1,3}(?:,\d{3})+|\d{1,10})(?:\.\d{1,2})?)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PriceLine();

    [GeneratedRegex(@"^\p{L}[\p{L}\p{N} &()'’/+,-]{0,69}$")]
    private static partial Regex Heading();
}
