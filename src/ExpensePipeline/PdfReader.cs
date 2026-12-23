using System.Security.Cryptography;
using UglyToad.PdfPig;

namespace ExpensePipeline;

public sealed record PdfDocumentData(byte[] Bytes, string Text, string Sha256)
{
    public bool HasText => Text.Count(char.IsLetterOrDigit) >= 40;
}

public static class PdfReader
{
    public static PdfDocumentData Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        using var pdf = PdfDocument.Open(bytes);
        var lines = new List<string>();
        foreach (var page in pdf.GetPages())
        {
            var line = new List<UglyToad.PdfPig.Content.Word>();
            foreach (var word in page.GetWords().OrderByDescending(w => w.BoundingBox.Bottom))
            {
                if (line.Count > 0 && line[0].BoundingBox.Bottom - word.BoundingBox.Bottom > 4) Flush();
                line.Add(word);
            }
            Flush();

            void Flush()
            {
                if (line.Count == 0) return;
                lines.Add(string.Join(' ', line.OrderBy(w => w.BoundingBox.Left).Select(w => w.Text)));
                line.Clear();
            }
        }
        return new PdfDocumentData(bytes, string.Join('\n', lines), Convert.ToHexString(SHA256.HashData(bytes)));
    }
}
