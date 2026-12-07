using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace MerchantCommerceApi.Helpers;

public static class OpenRouterClient
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(20)
    };

    private static (string? ApiKey, string Model) LoadConfig()
    {
        var apiKey = Environment.GetEnvironmentVariable("OPENROUTER_API_KEY");
        var model = Environment.GetEnvironmentVariable("OPENROUTER_MODEL");

        var candidatePaths = new[]
        {
            Path.Combine(AppContext.BaseDirectory, ".env"),
            Path.Combine(Directory.GetCurrentDirectory(), ".env"),
            Path.Combine(Directory.GetCurrentDirectory(), "backend", ".env")
        };

        foreach (var path in candidatePaths)
        {
            if (!File.Exists(path)) continue;
            foreach (var rawLine in File.ReadAllLines(path))
            {
                var line = rawLine.Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith('#')) continue;
                var idx = line.IndexOf('=');
                if (idx <= 0) continue;
                var k = line[..idx].Trim();
                var v = line[(idx + 1)..].Trim().Trim('"').Trim('\'');
                if (k == "OPENROUTER_API_KEY" && string.IsNullOrWhiteSpace(apiKey)) apiKey = v;
                if (k == "OPENROUTER_MODEL" && string.IsNullOrWhiteSpace(model)) model = v;
            }
        }

        return (apiKey, string.IsNullOrWhiteSpace(model) ? "openai/gpt-4o-mini" : model);
    }

    public static string GetModelName() => LoadConfig().Model;

    public static bool IsConfigured() => !string.IsNullOrWhiteSpace(LoadConfig().ApiKey);

    public static async Task<JsonDocument?> CompleteJsonAsync(string systemPrompt, string userPrompt)
    {
        var (apiKey, model) = LoadConfig();
        if (string.IsNullOrWhiteSpace(apiKey)) return null;

        try
        {
            var payload = new
            {
                model,
                temperature = 0.2,
                response_format = new { type = "json_object" },
                messages = new[]
                {
                    new { role = "system", content = systemPrompt },
                    new { role = "user", content = userPrompt }
                }
            };

            using var req = new HttpRequestMessage(HttpMethod.Post, "https://openrouter.ai/api/v1/chat/completions");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            req.Headers.TryAddWithoutValidation("HTTP-Referer", "http://localhost:5173");
            req.Headers.TryAddWithoutValidation("X-Title", "Agentic Commerce Platform");
            req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

            using var resp = await Http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) return null;

            var body = await resp.Content.ReadAsStringAsync();
            using var rootDoc = JsonDocument.Parse(body);
            if (!rootDoc.RootElement.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
                return null;

            var content = choices[0].GetProperty("message").GetProperty("content").GetString();
            if (string.IsNullOrWhiteSpace(content)) return null;

            content = StripCodeFences(content);
            return JsonDocument.Parse(content);
        }
        catch
        {
            return null;
        }
    }

    private static string StripCodeFences(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.StartsWith("```"))
        {
            var firstNewline = trimmed.IndexOf('\n');
            if (firstNewline >= 0) trimmed = trimmed[(firstNewline + 1)..];
            if (trimmed.EndsWith("```")) trimmed = trimmed[..^3];
        }
        return trimmed.Trim();
    }
}
