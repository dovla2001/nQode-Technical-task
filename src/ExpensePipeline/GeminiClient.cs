using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ExpensePipeline;

public sealed class FatalApiException(string message) : Exception(message);

public sealed class ApiException(string message) : Exception(message);

public sealed partial class GeminiClient(
    HttpClient http, string apiKey, string model, int requestsPerMinute,
    string baseUrl = "https://generativelanguage.googleapis.com",
    Func<TimeSpan, Task>? delay = null)
{
    private const int MaxAttempts = 6;
    private readonly Func<TimeSpan, Task> _delay = delay ?? Task.Delay;
    private readonly TimeSpan _interval = TimeSpan.FromSeconds(60.0 / requestsPerMinute);
    private DateTime _nextRequest = DateTime.MinValue;

    public string Model => model;

    public async Task<string> GenerateJsonAsync(string system, string prompt, JsonNode schema, byte[]? pdf = null)
    {
        var parts = new JsonArray { new JsonObject { ["text"] = prompt } };
        if (pdf is not null)
            parts.Add(new JsonObject
            {
                ["inlineData"] = new JsonObject
                {
                    ["mimeType"] = "application/pdf", ["data"] = Convert.ToBase64String(pdf)
                }
            });

        var body = new JsonObject
        {
            ["systemInstruction"] = new JsonObject
            {
                ["parts"] = new JsonArray { new JsonObject { ["text"] = system } }
            },
            ["contents"] = new JsonArray { new JsonObject { ["role"] = "user", ["parts"] = parts } },
            ["generationConfig"] = new JsonObject
            {
                ["responseFormat"] = new JsonObject
                {
                    ["text"] = new JsonObject
                    {
                        ["mimeType"] = "APPLICATION_JSON", ["schema"] = schema.DeepClone()
                    }
                }
            }
        }.ToJsonString();

        for (var attempt = 1; ; attempt++)
        {
            await PaceAsync();
            string error;
            TimeSpan? serverDelay = null;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post,
                    $"{baseUrl}/v1beta/models/{model}:generateContent");
                request.Headers.Add("x-goog-api-key", apiKey);
                request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                using var response = await http.SendAsync(request);
                var text = await response.Content.ReadAsStringAsync();

                if (response.IsSuccessStatusCode)
                    return ReadAnswer(text);

                error = $"HTTP {(int)response.StatusCode}: {Shorten(text)}";
                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                        or HttpStatusCode.NotFound || text.Contains("API_KEY_INVALID"))
                    throw new FatalApiException($"Gemini refused the request, check the API key and model. {error}");

                var temporary = response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout
                                || (int)response.StatusCode >= 500;
                if (!temporary) throw new ApiException(error);
                serverDelay = response.Headers.RetryAfter?.Delta ?? ReadRetryDelay(text);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
            {
                error = $"Network error: {e.Message}";
            }

            if (attempt == MaxAttempts) throw new ApiException($"Gave up after {MaxAttempts} attempts. {error}");

            var backoff = TimeSpan.FromSeconds(Math.Pow(2, attempt) + Random.Shared.NextDouble());
            if (serverDelay > backoff) backoff = serverDelay.Value + TimeSpan.FromSeconds(1);
            if (backoff > TimeSpan.FromSeconds(90)) backoff = TimeSpan.FromSeconds(90);
            Console.WriteLine($"    temporary error, retry {attempt}/{MaxAttempts - 1} in {backoff.TotalSeconds:0} s ({Shorten(error, 110)})");
            await _delay(backoff);
        }
    }

    private async Task PaceAsync()
    {
        var wait = _nextRequest - DateTime.UtcNow;
        if (wait > TimeSpan.Zero) await _delay(wait);
        _nextRequest = DateTime.UtcNow + _interval;
    }

    private static string ReadAnswer(string response)
    {
        try
        {
            var parts = JsonNode.Parse(response)?["candidates"]?[0]?["content"]?["parts"]?.AsArray();
            var answer = string.Concat(parts?
                .Where(p => p?["thought"]?.GetValue<bool>() != true)
                .Select(p => p?["text"]?.GetValue<string>()) ?? []);
            if (answer.Length > 0) return answer;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentOutOfRangeException) { }
        throw new InvalidAnswerException($"The model returned no text: {Shorten(response)}");
    }

    private static TimeSpan? ReadRetryDelay(string error)
    {
        var match = RetryDelay().Match(error);
        return match.Success ? TimeSpan.FromSeconds(double.Parse(match.Groups[1].Value)) : null;
    }

    private static string Shorten(string text, int max = 300)
    {
        text = Whitespace().Replace(text, " ").Trim();
        return text.Length <= max ? text : text[..max] + "...";
    }

    [GeneratedRegex("\"retryDelay\"\\s*:\\s*\"([0-9.]+)s\"")] private static partial Regex RetryDelay();
    [GeneratedRegex("\\s+")] private static partial Regex Whitespace();
}
