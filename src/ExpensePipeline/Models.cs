using System.Text.Json.Serialization;
using CsvHelper.Configuration.Attributes;

namespace ExpensePipeline;

public sealed record Claim
{
    [Name("id")] public int Id { get; init; }
    [Name("employee")] public string Employee { get; init; } = "";
    [Name("submitted_date")] public string SubmittedDate { get; init; } = "";
    [Name("amount_eur")] public decimal AmountEur { get; init; }
    [Name("description")] public string Description { get; init; } = "";
    [Name("document")] public string Document { get; init; } = "";
}

public sealed record Result(
    [property: Name("id")] int Id,
    [property: Name("category")] string Category,
    [property: Name("amount_eur"), Format("0.00")] decimal AmountEur,
    [property: Name("decision")] string Decision,
    [property: Name("reasoning")] string Reasoning);

public static class Categories
{
    public const string Meal = "meal", Transport = "transport", Accommodation = "accommodation",
        Equipment = "equipment", Software = "software", Services = "services", Other = "other";

    public static readonly string[] All =
        [Meal, Transport, Accommodation, Equipment, Software, Services, Other];
}

public static class Decisions
{
    public const string Approved = "APPROVED", Rejected = "REJECTED", ManualReview = "MANUAL_REVIEW";
}

public sealed record DocumentFacts
{
    [JsonPropertyName("vendor")] public string Vendor { get; init; } = "";
    [JsonPropertyName("document_number")] public string? DocumentNumber { get; init; }
    [JsonPropertyName("document_date")] public string? DocumentDate { get; init; }
    [JsonPropertyName("time")] public string? Time { get; init; }
    [JsonPropertyName("currency")] public string Currency { get; init; } = "";
    [JsonPropertyName("total")] public decimal Total { get; init; }
    [JsonPropertyName("is_credit_note")] public bool IsCreditNote { get; init; }
    [JsonPropertyName("items")] public List<LineItem> Items { get; init; } = [];
    [JsonPropertyName("client_name")] public string? ClientName { get; init; }
    [JsonPropertyName("transport_type")] public string TransportType { get; init; } = "none";
    [JsonPropertyName("has_business_purpose")] public bool HasBusinessPurpose { get; init; }
    [JsonPropertyName("description_matches_document")] public bool DescriptionMatchesDocument { get; init; }
    [JsonPropertyName("note")] public string Note { get; init; } = "";
}

public sealed record LineItem
{
    [JsonPropertyName("description")] public string Description { get; init; } = "";
    [JsonPropertyName("amount")] public decimal Amount { get; init; }
    [JsonPropertyName("category")] public string Category { get; init; } = Categories.Other;
    [JsonPropertyName("nights")] public int? Nights { get; init; }
    [JsonPropertyName("is_alcohol")] public bool IsAlcohol { get; init; }
    [JsonPropertyName("is_personal")] public bool IsPersonal { get; init; }
}

public sealed record Policy
{
    [JsonPropertyName("meal_limit_eur")] public required decimal MealLimit { get; init; }
    [JsonPropertyName("client_meal_limit_eur")] public required decimal ClientMealLimit { get; init; }
    [JsonPropertyName("accommodation_limit_per_night_eur")] public required decimal NightLimit { get; init; }
    [JsonPropertyName("manual_review_above_eur")] public required decimal ManualReviewAbove { get; init; }
    [JsonPropertyName("night_taxi_from_hour")] public required int NightTaxiFrom { get; init; }
    [JsonPropertyName("night_taxi_to_hour")] public required int NightTaxiTo { get; init; }
    [JsonPropertyName("amount_mismatch_decision")] public required string AmountMismatchDecision { get; init; }
    [JsonPropertyName("missing_purpose_decision")] public required string MissingPurposeDecision { get; init; }
}
