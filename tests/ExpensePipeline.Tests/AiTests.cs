using System.Net;
using System.Text.Json.Nodes;
using ExpensePipeline;

namespace ExpensePipeline.Tests;

public class AiTests
{
    private sealed class FakeHandler(params (HttpStatusCode Status, string Body)[] answers) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var (status, body) = answers[Math.Min(Calls++, answers.Length - 1)];
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    private const string Ok = """{"candidates":[{"content":{"parts":[{"text":"{}"}]}}]}""";

    private static (GeminiClient, List<TimeSpan>) Client(FakeHandler handler, int rpm = 100000)
    {
        var waits = new List<TimeSpan>();
        return (new GeminiClient(new HttpClient(handler), "key", "model", rpm,
            delay: t => { waits.Add(t); return Task.CompletedTask; }), waits);
    }

    [Fact]
    public async Task Temporary_errors_are_retried_and_the_server_delay_is_respected()
    {
        var handler = new FakeHandler(
            (HttpStatusCode.TooManyRequests, """{"error":{"details":[{"retryDelay":"37s"}]}}"""),
            (HttpStatusCode.ServiceUnavailable, "busy"), (HttpStatusCode.OK, Ok));
        var (client, waits) = Client(handler);
        Assert.Equal("{}", await client.GenerateJsonAsync("s", "p", new JsonObject()));
        Assert.Equal(3, handler.Calls);
        Assert.Contains(TimeSpan.FromSeconds(38), waits);
    }

    [Fact]
    public async Task A_lasting_error_ends_with_an_exception()
    {
        var handler = new FakeHandler((HttpStatusCode.ServiceUnavailable, "busy"));
        await Assert.ThrowsAsync<ApiException>(() => Client(handler).Item1.GenerateJsonAsync("s", "p", new JsonObject()));
        Assert.Equal(6, handler.Calls);
    }

    [Fact]
    public async Task A_wrong_key_is_not_retried()
    {
        var handler = new FakeHandler((HttpStatusCode.BadRequest, """{"error":{"details":[{"reason":"API_KEY_INVALID"}]}}"""));
        await Assert.ThrowsAsync<FatalApiException>(() => Client(handler).Item1.GenerateJsonAsync("s", "p", new JsonObject()));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Requests_are_spaced_out()
    {
        var (client, waits) = Client(new FakeHandler((HttpStatusCode.OK, Ok)), rpm: 12);
        await client.GenerateJsonAsync("s", "p", new JsonObject());
        await client.GenerateJsonAsync("s", "p", new JsonObject());
        Assert.InRange(Assert.Single(waits).TotalSeconds, 4, 5);
    }

    private static readonly PdfDocumentData Pdf = new([], "Receipt for a laptop bought in the shop, item 1 TOTAL 1.234,50 EUR", "x");

    private static string Answer(string amount, string total) =>
        $$"""{"currency":"EUR","total":{{total}},"items":[{"description":"Laptop","amount":{{amount}},"category":"equipment"}]}""";

    [Fact]
    public void Model_answers_are_checked_against_the_document()
    {
        Assert.Equal(1234.50m, FactExtractor.ParseAndValidate(Answer("1234.50", "1234.50"), Pdf).Total);
        Assert.Throws<InvalidAnswerException>(() => FactExtractor.ParseAndValidate(Answer("99", "99"), Pdf));
        Assert.Throws<InvalidAnswerException>(() => FactExtractor.ParseAndValidate(Answer("1000", "1234.50"), Pdf));
        Assert.Throws<InvalidAnswerException>(() => FactExtractor.ParseAndValidate("not json", Pdf));
    }
}
