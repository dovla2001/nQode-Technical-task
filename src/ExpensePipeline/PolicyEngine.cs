namespace ExpensePipeline;

public sealed class PolicyEngine(Policy policy)
{
    public Result Decide(Claim claim, DocumentFacts f, IReadOnlyList<int> duplicateIds)
    {
        var category = MainCategory(f);
        var inEuro = f.Currency.Trim().ToUpperInvariant() is "EUR" or "€" or "EURO";
        var amount = Math.Round(inEuro ? f.Total : claim.AmountEur, 2, MidpointRounding.AwayFromZero);

        Result Make(string decision, string reasoning) => new(claim.Id, category, amount, decision, reasoning);
        Result Reject(string reasoning) => Make(Decisions.Rejected, reasoning);
        Result Review(string reasoning) => Make(Decisions.ManualReview, reasoning);

        if (f.IsCreditNote || f.Total < 0)
            return Review($"Credit note from {f.Vendor} for {amount:0.00} EUR ({ItemNames(f.Items)}). " +
                          "Check which earlier claim it belongs to and whether that payment must be corrected.");
        if (duplicateIds.Count > 0)
            return Review($"The same document ({f.Vendor}, no. {f.DocumentNumber ?? "unknown"}) was also submitted in " +
                          $"claim {string.Join(", ", duplicateIds)}. Check which claim is valid and pay it only once.");
        if (!inEuro)
            return Review($"The document is in {f.Currency} ({f.Total:0.00}), so the EUR amount is taken from the claim. " +
                          "Check the exchange rate and the converted amount.");

        if (Math.Abs(amount - claim.AmountEur) > 0.005m)
            return Make(policy.AmountMismatchDecision,
                $"The claim asks for {claim.AmountEur:0.00} EUR, but the document from {f.Vendor} shows {amount:0.00} EUR. " +
                (policy.AmountMismatchDecision == Decisions.ManualReview
                    ? "Check the correct amount with the employee."
                    : "The amounts must match."));

        var alcohol = f.Items.Where(i => i.IsAlcohol).ToList();
        if (alcohol.Count > 0)
            return Reject($"The document includes alcohol ({ItemNames(alcohol)}, {alcohol.Sum(i => i.Amount):0.00} EUR), " +
                          "which is not reimbursed.");

        var personal = f.Items.Where(i => i.IsPersonal).ToList();
        if (personal.Count > 0)
            return Reject($"The document shows personal items ({ItemNames(personal)}), which are not reimbursed." +
                          (f.DescriptionMatchesDocument ? "" : $" They do not match the claim description \"{claim.Description}\"."));

        if (Total(f, Categories.Meal) is var meals and > 0)
        {
            var withClient = !string.IsNullOrWhiteSpace(f.ClientName);
            var limit = withClient ? policy.ClientMealLimit : policy.MealLimit;
            if (meals > limit)
                return Reject($"The meal costs {meals:0.00} EUR, over the {limit:0.00} EUR limit for a meal " +
                              (withClient ? $"with a client ({f.ClientName})." : "without a named client."));
        }

        foreach (var room in f.Items.Where(i => i.Category == Categories.Accommodation && i.Nights > 0))
            if (room.Amount / room.Nights!.Value is var perNight && perNight > policy.NightLimit)
                return Reject($"The accommodation at {f.Vendor} costs {perNight:0.00} EUR per night, " +
                              $"over the {policy.NightLimit:0.00} EUR limit.");

        var onlyPublicTransport = f.TransportType == "public" && f.Items.All(i => i.Category == Categories.Transport);
        if (!f.HasBusinessPurpose && !onlyPublicTransport)
            return Make(policy.MissingPurposeDecision,
                $"The description \"{claim.Description}\" and the document ({ItemNames(f.Items)}) do not show a clear business purpose. " +
                (policy.MissingPurposeDecision == Decisions.ManualReview
                    ? "Ask the employee what was bought and why."
                    : "The claim can be submitted again with an explanation."));

        if (!f.DescriptionMatchesDocument)
            return Review($"The claim says \"{claim.Description}\", but the document from {f.Vendor} shows {ItemNames(f.Items)}. " +
                          "Check whether the right document was attached.");

        if (f.TransportType == "taxi" && IsNight(f.Time))
            return Review($"The taxi ride was at {f.Time}, an unusual time for \"{claim.Description}\". " +
                          "Check with the employee whether the ride was for business.");

        if (f.Items.Any(i => i.Category == Categories.Accommodation && !(i.Nights > 0)))
            return Review($"The number of nights at {f.Vendor} is not clear from the document. " +
                          $"Check that the price is within {policy.NightLimit:0.00} EUR per night.");

        var purchases = f.Items.Where(i => i.Category is Categories.Equipment or Categories.Software or Categories.Services).ToList();
        if (purchases.Sum(i => i.Amount) is var spent && spent > policy.ManualReviewAbove)
            return Review($"{ItemNames(purchases)}: {spent:0.00} EUR, over the {policy.ManualReviewAbove:0.00} EUR limit for automatic approval. " +
                          "Check that the purchase was needed and agreed in advance.");

        return Make(Decisions.Approved, ApprovalReason(claim, f, category, amount));
    }

    public static string MainCategory(DocumentFacts f) => f.Items
        .GroupBy(i => i.Category)
        .OrderByDescending(g => Math.Abs(g.Sum(i => i.Amount)))
        .ThenBy(g => Array.IndexOf(Categories.All, g.Key))
        .First().Key;

    private string ApprovalReason(Claim claim, DocumentFacts f, string category, decimal amount)
    {
        var rule = category switch
        {
            Categories.Meal when !string.IsNullOrWhiteSpace(f.ClientName) =>
                $"it is within the {policy.ClientMealLimit:0.00} EUR limit for a meal with a named client ({f.ClientName})",
            Categories.Meal => $"it is within the {policy.MealLimit:0.00} EUR meal limit",
            Categories.Transport when f.TransportType == "public" => "public transport is always approved",
            Categories.Transport when f.TransportType == "taxi" => $"the taxi was for business (\"{claim.Description}\")",
            Categories.Accommodation =>
                $"the highest price per night is {f.Items.Where(i => i.Nights > 0).Max(i => i.Amount / i.Nights!.Value):0.00} EUR, " +
                $"within the {policy.NightLimit:0.00} EUR limit",
            Categories.Equipment or Categories.Software or Categories.Services =>
                $"it is not over the {policy.ManualReviewAbove:0.00} EUR limit",
            _ => "it has a business purpose and breaks no policy rule"
        };
        return $"{ItemNames(f.Items)} from {f.Vendor} for {amount:0.00} EUR. The amount matches the claim and {rule}.";
    }

    private bool IsNight(string? time) => TimeOnly.TryParse(time, out var t)
        && (t.Hour >= policy.NightTaxiFrom || t.Hour < policy.NightTaxiTo);

    private static decimal Total(DocumentFacts f, string category) =>
        f.Items.Where(i => i.Category == category).Sum(i => i.Amount);

    private static string ItemNames(IEnumerable<LineItem> items) =>
        string.Join(", ", items.Select(i => i.Description.ReplaceLineEndings(" ").Trim()));
}
