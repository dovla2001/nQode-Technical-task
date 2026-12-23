using System.Globalization;
using CsvHelper;

namespace ExpensePipeline;

public static class Evaluation
{
    private sealed record Row(string Id, string Category, string Amount, string Decision);

    public static int Compare(string expectedPath, string actualPath)
    {
        var expected = Load(expectedPath);
        var actual = Load(actualPath).ToDictionary(r => r.Id);
        var differences = 0;
        foreach (var e in expected)
        {
            if (actual.GetValueOrDefault(e.Id) is { } a && a == e) continue;
            differences++;
            var got = actual.GetValueOrDefault(e.Id);
            Console.WriteLine($"claim {e.Id}: expected {e.Category} {e.Amount} {e.Decision}, " +
                              (got is null ? "got nothing" : $"got {got.Category} {got.Amount} {got.Decision}"));
        }
        Console.WriteLine($"{expected.Count - differences}/{expected.Count} claims match the labels.");
        return differences == 0 ? 0 : 3;
    }

    private static List<Row> Load(string path)
    {
        using var csv = new CsvReader(new StreamReader(path), CultureInfo.InvariantCulture);
        csv.Read();
        csv.ReadHeader();
        var rows = new List<Row>();
        while (csv.Read())
            rows.Add(new Row(csv["id"]!, csv["category"]!, csv["amount_eur"]!, csv["decision"]!));
        return rows;
    }
}
