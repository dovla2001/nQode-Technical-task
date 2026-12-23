using System.Text.Json;
using ExpensePipeline;

namespace ExpensePipeline.Tests;

public class PolicyEngineTests
{
    private static readonly Policy Policy =
        JsonSerializer.Deserialize<Policy>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "policy.json")))!;

    private static LineItem Item(string category, decimal amount, int? nights = null, bool alcohol = false, bool personal = false) =>
        new() { Description = category, Category = category, Amount = amount, Nights = nights, IsAlcohol = alcohol, IsPersonal = personal };

    private static DocumentFacts Facts(params LineItem[] items) => new()
    {
        Vendor = "Shop", DocumentNumber = "1", Currency = "EUR", Total = items.Sum(i => i.Amount), Items = [.. items],
        HasBusinessPurpose = true, DescriptionMatchesDocument = true
    };

    private static Result Decide(DocumentFacts facts, decimal? claimed = null, params int[] duplicates) =>
        new PolicyEngine(Policy).Decide(new Claim { Id = 1, AmountEur = claimed ?? facts.Total, Description = "work" }, facts, duplicates);

    [Theory]
    [InlineData("meal", 30, "APPROVED")]
    [InlineData("meal", 30.01, "REJECTED")]
    [InlineData("equipment", 200, "APPROVED")]
    [InlineData("software", 200.01, "MANUAL_REVIEW")]
    [InlineData("services", 200.01, "MANUAL_REVIEW")]
    public void Limits_are_inclusive(string category, double amount, string decision) =>
        Assert.Equal(decision, Decide(Facts(Item(category, (decimal)amount))).Decision);

    [Theory]
    [InlineData("Beta Ltd", 80, "APPROVED")]
    [InlineData("Beta Ltd", 80.01, "REJECTED")]
    [InlineData(null, 50, "REJECTED")]
    public void Client_limit_needs_a_client_name(string? client, double amount, string decision) =>
        Assert.Equal(decision, Decide(Facts(Item("meal", (decimal)amount)) with { ClientName = client }).Decision);

    [Fact]
    public void Accommodation_limit_is_per_night_and_ignores_other_items()
    {
        Assert.Equal("APPROVED", Decide(Facts(Item("accommodation", 240, 2))).Decision);
        Assert.Equal("REJECTED", Decide(Facts(Item("accommodation", 150, 1), Item("accommodation", 150, 1))).Decision);
        Assert.Equal("APPROVED", Decide(Facts(Item("accommodation", 110, 1), Item("meal", 20), Item("transport", 10))).Decision);
        Assert.Equal("MANUAL_REVIEW", Decide(Facts(Item("accommodation", 100))).Decision);
    }

    [Fact]
    public void Alcohol_and_personal_items_are_rejected()
    {
        Assert.Equal("REJECTED", Decide(Facts(Item("meal", 10), Item("meal", 4, alcohol: true))).Decision);
        Assert.Equal("REJECTED", Decide(Facts(Item("other", 10, personal: true))).Decision);
    }

    [Fact]
    public void Amount_must_match_and_the_result_uses_the_document_amount()
    {
        var result = Decide(Facts(Item("transport", 10)), claimed: 30);
        Assert.Equal(("REJECTED", 10m), (result.Decision, result.AmountEur));
    }

    [Fact]
    public void Credit_notes_duplicates_and_foreign_currency_go_to_review()
    {
        Assert.Equal("MANUAL_REVIEW", Decide(Facts(Item("equipment", -20)) with { IsCreditNote = true }).Decision);
        Assert.Contains("claim 7", Decide(Facts(Item("meal", 10)), null, 7).Reasoning);
        Assert.Equal("MANUAL_REVIEW", Decide(Facts(Item("meal", 10)) with { Currency = "RSD" }).Decision);
    }

    [Theory]
    [InlineData("taxi", "14:20", true, "APPROVED")]
    [InlineData("taxi", "03:10", true, "MANUAL_REVIEW")]
    [InlineData("taxi", "14:20", false, "REJECTED")]
    [InlineData("public", "03:10", false, "APPROVED")]
    public void Transport(string type, string time, bool purpose, string decision) =>
        Assert.Equal(decision, Decide(Facts(Item("transport", 12)) with
            { TransportType = type, Time = time, HasBusinessPurpose = purpose }).Decision);

    [Fact]
    public void Category_has_the_largest_total_not_the_largest_item() =>
        Assert.Equal("software", PolicyEngine.MainCategory(Facts(Item("equipment", 50), Item("software", 30), Item("software", 30))));
}
