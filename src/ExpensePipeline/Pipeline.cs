using System.Globalization;
using CsvHelper;

namespace ExpensePipeline;

public sealed class Pipeline(FactExtractor extractor, PolicyEngine engine)
{
    private const int MaxFailuresInARow = 3;

    private sealed record Work(Claim Claim, PdfDocumentData? Pdf, DocumentFacts? Facts, string? Error);

    public async Task<List<Result>> RunAsync(IReadOnlyList<Claim> claims, string documentsFolder)
    {
        var work = new List<Work>();
        var failuresInARow = 0;
        foreach (var claim in claims)
        {
            Console.WriteLine($"[{work.Count + 1}/{claims.Count}] claim {claim.Id}, {claim.Document}");
            PdfDocumentData? pdf = null;
            try
            {
                pdf = PdfReader.Read(Path.Combine(documentsFolder, Path.GetFileName(claim.Document)));
            }
            catch (Exception e)
            {
                Console.WriteLine($"    cannot read the document: {e.Message}");
                work.Add(new Work(claim, null, null, "The document is missing or cannot be opened."));
                continue;
            }

            if (failuresInARow >= MaxFailuresInARow)
            {
                work.Add(new Work(claim, pdf, null, "The AI service was not available."));
                continue;
            }

            try
            {
                work.Add(new Work(claim, pdf, await extractor.ExtractAsync(claim, pdf), null));
                failuresInARow = 0;
            }
            catch (InvalidAnswerException e)
            {
                Console.WriteLine($"    {e.Message}");
                work.Add(new Work(claim, pdf, null, "The AI model could not read the document reliably."));
            }
            catch (ApiException e)
            {
                Console.WriteLine($"    {e.Message}");
                work.Add(new Work(claim, pdf, null, "The AI service was not available."));
                if (++failuresInARow == MaxFailuresInARow)
                    Console.WriteLine("    The AI service keeps failing, so the remaining claims are not sent to it.");
            }
        }

        return work.Select(w => w.Facts is null
            ? new Result(w.Claim.Id, Categories.Other, w.Claim.AmountEur, Decisions.ManualReview,
                $"{w.Error} The amount is taken from the claim; check the document, category and amount by hand.")
            : engine.Decide(w.Claim, w.Facts, work.Where(o => o != w && SameDocument(w, o)).Select(o => o.Claim.Id).ToList()))
            .ToList();
    }

    public int FailedCount(IEnumerable<Result> results) =>
        results.Count(r => r.Reasoning.StartsWith("The AI ") || r.Reasoning.StartsWith("The document is missing"));

    private static bool SameDocument(Work a, Work b)
    {
        if (a.Pdf is not null && b.Pdf is not null && a.Pdf.Sha256 == b.Pdf.Sha256) return true;
        return a.Facts is { DocumentNumber.Length: > 0 } x && b.Facts is { DocumentNumber.Length: > 0 } y
            && Same(x.DocumentNumber, y.DocumentNumber) && Same(x.Vendor, y.Vendor)
            && x.DocumentDate == y.DocumentDate && x.Total == y.Total;

        static bool Same(string? l, string? r) =>
            string.Equals(l?.Trim(), r?.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public static List<Claim> LoadClaims(string path)
    {
        using var csv = new CsvReader(new StreamReader(path), CultureInfo.InvariantCulture);
        return csv.GetRecords<Claim>().ToList();
    }

    public static void SaveResults(string path, IEnumerable<Result> results)
    {
        using var csv = new CsvWriter(new StreamWriter(path), CultureInfo.InvariantCulture);
        csv.WriteRecords(results);
    }
}
