using System.Text;
using System.Text.RegularExpressions;
using ChatServe.Api.Ai;
using ChatServe.Api.Data;
using ChatServe.Api.Orders;

namespace ChatServe.Api.Messaging;

internal static partial class CatalogReply
{
    public static string? TryBuild(Restaurant restaurant, string request, bool romanUrdu)
    {
        if (!MenuRequest().IsMatch(request.Trim())) return null;

        const int itemLimit = 15;
        const int dealLimit = 5;
        var items = restaurant.MenuItems.Where(item => item.IsAvailable).OrderBy(item => item.SortOrder).ThenBy(item => item.Id).ToArray();
        var deals = restaurant.Deals.Where(deal => deal.IsActive).OrderBy(deal => deal.Id).ToArray();
        var additional = TrainingMenu.ReadAdditionalItems(restaurant);
        if (items.Length == 0 && deals.Length == 0 && additional.Count == 0)
            return romanUrdu ? "Abhi koi item available nahi hai. Aap kya dhoond rahe hain?" : "Nothing is listed as available right now. What are you looking for?";

        var title = BusinessTerms.For(restaurant.BusinessType).MenuTitle;
        var result = new StringBuilder().AppendLine($"*{title}*");
        var shownItems = Math.Min(items.Length, itemLimit - Math.Min(5, additional.Count));
        foreach (var category in items.Take(shownItems).GroupBy(item => item.Category))
        {
            result.AppendLine().AppendLine($"*{Short(category.Key, 60)}*");
            foreach (var item in category)
                result.AppendLine($"- {Short(item.Name, 85)} — {restaurant.Currency} {Money.Format(item.Price)}");
        }

        if (additional.Count > 0)
        {
            result.AppendLine().AppendLine(romanUrdu ? "*Aur items (availability staff se check karein)*" : "*More items (check availability with staff)*");
            foreach (var category in additional.Take(itemLimit - shownItems).GroupBy(item => item.Category))
            {
                result.AppendLine($"*{Short(category.Key, 60)}*");
                foreach (var item in category)
                    result.AppendLine($"- {Short(item.Name, 85)} — {restaurant.Currency} {Money.Format(item.Price)}");
            }
        }

        if (deals.Length > 0)
        {
            result.AppendLine().AppendLine(romanUrdu ? "*Abhi ki deals*" : "*Current deals*");
            foreach (var deal in deals.Take(dealLimit))
                result.AppendLine($"- {Short(deal.Name, 85)} — {restaurant.Currency} {Money.Format(deal.Price)} ({Short(deal.Details, 100)})");
        }

        result.AppendLine();
        if (items.Length > shownItems || additional.Count > itemLimit - shownItems || deals.Length > dealLimit)
            result.Append(romanUrdu ? "Aur options ke liye category ya item ka naam bata dein." : "Tell me a category or item name to see more options.");
        else
            result.Append(romanUrdu ? "Aapko kaunsa item pasand aaya?" : "Which item would you like to know more about?");
        return result.ToString();
    }

    private static string Short(string value, int length)
    {
        var line = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return line.Length <= length ? line : line[..(char.IsHighSurrogate(line[length - 1]) ? length - 1 : length)].TrimEnd() + "…";
    }

    [GeneratedRegex(@"^(?:(?:please|show me(?: your)?|send me(?: your)?|mujhe|mujy|bhai)[ ,]+)?(?:menu|catalog(?:ue)?|price list|products|services|مینو|قیمتوں کی فہرست)(?:\s+(?:please|dikhao|dikha dein|dikha do|dekhao|bhejo|bhej dein|bhej do|batao|bata dein|mil sakta hai|دکھائیں|بھیج دیں))?[.?!؟۔]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MenuRequest();
}
