# Expense pipeline

A C# console application that processes expense claims. For each claim it reads the PDF document and writes
the category, the amount in EUR, a decision (`APPROVED`, `REJECTED` or `MANUAL_REVIEW`) and a short reason
to `results.csv`.

**The idea:** the AI model reads the documents, and plain code makes the decisions. The model is good at
understanding "Draft beer 0.5 l" or "taxi to meetng with cleint". Limits, sums and duplicates must be exact
and explainable, so they are in code.

## How to run

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) and a free Gemini API key from
[aistudio.google.com/api-keys](https://aistudio.google.com/api-keys).

Set the key in the terminal and run the application from the repository root:

```
:: Windows cmd
set GEMINI_API_KEY=your-key
dotnet run --project src/ExpensePipeline
```

```
# PowerShell
$env:GEMINI_API_KEY="your-key"

# Linux / macOS
export GEMINI_API_KEY=your-key
```

The key is read only from the environment and is never written to a file. A full run takes about 4 minutes,
because requests are spaced out to stay within the free limit.

| Optional variable | Default | Meaning |
|---|---|---|
| `GEMINI_MODEL` | `gemini-flash-lite-latest` | Model name |
| `GEMINI_RPM` | `12` | Maximum requests per minute |
| `GEMINI_BASE_URL` | Google's address | Another address, for testing with a fake server |

Other commands:

```
dotnet test                                           # unit tests, no key needed
dotnet run --project src/ExpensePipeline -- --check   # compare results.csv with eval/expected.csv
```

## AI model

Google Gemini Flash-Lite, called directly over REST. Reasons:

- The free tier allows about 500 requests per day. One run needs 40, so there is room for repeated runs.
- It can return JSON that follows a schema.
- It accepts PDF files directly, which covers scanned documents.
- Reading short invoices is a simple task, so a small model is enough.

## How it arrives at the results

1. **Load** `data/claims.csv`, the PDFs and the policy values from `policy.json`.
2. **Read the PDF text** with PdfPig. If a PDF has no text (a scan), the file itself is sent to the model.
3. **Extract facts with AI.** One request per claim returns the vendor, number, currency, total and line items
   (with category, nights, alcohol, personal use), the client name, the type of transport, and whether the claim
   has a business purpose and describes the same purchase as the document. The model is not asked for a decision
   and does not see the claimed amount, so it cannot copy it.
4. **Check the answer.** The line items must add up to the total, and the total must be printed on the document.
   If not, the model is asked again, at most 3 times in total. After that the claim goes to manual review.
5. **Find duplicates** by file hash, and by vendor, number, date and total.
6. **Decide** in `PolicyEngine.cs`. The first rule that applies wins:

| Order | Check | Decision |
|---|---|---|
| 1 | Credit note, duplicate, currency other than EUR | MANUAL_REVIEW |
| 2 | Amount differs from the claim | REJECTED |
| 3 | Alcohol or personal items | REJECTED |
| 4 | Over the meal limit or the limit per night | REJECTED |
| 5 | No clear business purpose (public transport is exempt) | REJECTED |
| 6 | Different purchase than described, taxi at night, unknown number of nights | MANUAL_REVIEW |
| 7 | Equipment, software and services over 200 EUR | MANUAL_REVIEW |
| 8 | Everything else | APPROVED |

The reasoning text is built in code from the extracted facts, so it always agrees with the decision.

### Where the policy is open to interpretation

- **REJECTED or MANUAL_REVIEW?** A clear violation is rejected. A doubt that a person can resolve goes to review.
- **Different amount and missing purpose** are rejected, because the policy says "must". Both can be changed to
  `MANUAL_REVIEW` in `policy.json`.
- **Duplicates:** all copies go to review, not only the later one, because the pipeline cannot know which is valid.
- **Alcohol:** one alcoholic item rejects the whole claim. The policy does not mention partial approval.
- **Taxi between 22:00 and 06:00** goes to review even if the description says "business meeting".
- **Hotel invoices** are split: the nightly limit applies to the room only, and the meal limit to the dinner.
- **amount_eur** is the amount on the document, not the claimed one.
- **Equipment, software and services** on one document are added together for the 200 EUR limit.

### Rate limits and errors

- Requests are sent one at a time, at most 12 per minute (the limit is about 15).
- HTTP 429, 408, 5xx and network errors are retried up to 5 times with growing pauses. A delay requested by the
  server is respected, up to 90 seconds.
- A wrong key or model stops the run at once with a clear message.
- If one claim fails for good, it goes to manual review and the run continues. After 3 service failures in a row,
  the remaining claims are not sent.
- Valid answers are saved in `.cache/`. After an interruption, run again and only the missing claims are sent.
  The cache key includes the model, prompt, schema and document, so any change causes a new request.
  Delete `.cache/` to force a completely new run.
- Text inside documents is treated as data. The model is told to ignore instructions in it, and even a fooled
  model cannot change the limits.

## Protection from regressions (bonus)

After every change of the prompt or model, I would run the pipeline again and use `--check` to compare the results with
the expected answers in `eval/expected.csv`, which I labelled according to my reading of the policy. Any difference
would be reviewed before the change is accepted, especially a claim that wrongly became `APPROVED`.

## What I would improve with more time

- Exchange rates for the document's date, instead of manual review for foreign currencies.
- Tests with real scans, photos and documents in several languages.
- Duplicate search across earlier months, not only within one `claims.csv`.
- A simple screen where the reviewer sees the PDF next to the reasoning and confirms or corrects the decision.
- Comparing dates: a claim submitted before the document date, or long after it.
