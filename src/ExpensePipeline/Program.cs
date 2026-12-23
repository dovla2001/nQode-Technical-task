using System.Globalization;
using System.Text.Json;
using ExpensePipeline;

CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = System.Text.Encoding.UTF8;

const string claimsPath = "data/claims.csv", documentsFolder = "data/documents", policyPath = "policy.json",
    resultsPath = "results.csv", expectedPath = "eval/expected.csv";

try
{
    if (args.Contains("--check")) return Evaluation.Compare(expectedPath, resultsPath);

    var apiKey = Environment.GetEnvironmentVariable("GEMINI_API_KEY");
    if (string.IsNullOrWhiteSpace(apiKey))
    {
        Console.Error.WriteLine("Set the GEMINI_API_KEY environment variable first (see README.md).");
        return 1;
    }
    var model = Environment.GetEnvironmentVariable("GEMINI_MODEL") ?? "gemini-flash-lite-latest";
    var baseUrl = Environment.GetEnvironmentVariable("GEMINI_BASE_URL") ?? "https://generativelanguage.googleapis.com";
    var rpm = int.TryParse(Environment.GetEnvironmentVariable("GEMINI_RPM"), out var r) && r > 0 ? r : 12;

    var policy = JsonSerializer.Deserialize<Policy>(File.ReadAllText(policyPath))!;
    var claims = Pipeline.LoadClaims(claimsPath);
    Console.WriteLine($"{claims.Count} claims, model {model}, at most {rpm} requests per minute.");

    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
    var client = new GeminiClient(http, apiKey.Trim(), model, rpm, baseUrl);
    var pipeline = new Pipeline(new FactExtractor(client, ".cache"), new PolicyEngine(policy));
    var results = await pipeline.RunAsync(claims, documentsFolder);
    Pipeline.SaveResults(resultsPath, results);

    Console.WriteLine();
    foreach (var group in results.GroupBy(x => x.Decision).OrderBy(g => g.Key))
        Console.WriteLine($"{group.Key,-14} {group.Count()}");
    Console.WriteLine($"Saved to {Path.GetFullPath(resultsPath)}");

    var failed = pipeline.FailedCount(results);
    if (failed == 0) return 0;
    Console.WriteLine($"WARNING: {failed} claims were not processed. Run again: finished claims are read from .cache.");
    return 2;
}
catch (Exception e) when (e is FatalApiException or IOException or JsonException or CsvHelper.CsvHelperException)
{
    Console.Error.WriteLine($"Error: {e.Message}");
    return 1;
}
