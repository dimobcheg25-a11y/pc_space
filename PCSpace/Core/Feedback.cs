using System.Net.Http;
using System.Reflection;

namespace PCSpace.Core;

/// <summary>
/// Sends feedback straight from the app to a Google Form; answers land in the owner's Google Sheet.
/// The form is set in PCSpace.csproj (FeedbackForm): "FORM_ID|kind=entry.N|message=entry.N|contact=entry.N|system=entry.N".
/// A Google Form accepts anonymous answers by design, so no secret is stored in the app.
/// </summary>
public static class Feedback
{
    private static readonly HttpClient Http = CreateClient();
    private static DateTime _lastSent = DateTime.MinValue;

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("PCSpace-Feedback/1.0");
        return c;
    }

    private sealed record Config(string FormId, Dictionary<string, string> Fields);

    private static Config? Read()
    {
        var raw = typeof(Feedback).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "FeedbackForm")?.Value;
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var parts = raw.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2 || parts[0].Length < 10) return null;
        var fields = parts.Skip(1).Select(p => p.Split('=', 2)).Where(kv => kv.Length == 2 && kv[1].StartsWith("entry."))
            .ToDictionary(kv => kv[0], kv => kv[1]);
        return fields.ContainsKey("message") ? new Config(parts[0], fields) : null;
    }

    public static bool IsConfigured => Read() != null;

    /// <summary>Seconds to wait before the next message may be sent (simple protection against repeats).</summary>
    public static int CooldownLeft => Math.Max(0, 30 - (int)(DateTime.UtcNow - _lastSent).TotalSeconds);

    public static async Task SendAsync(string kind, string message, string contact, string system)
    {
        var cfg = Read() ?? throw new InvalidOperationException("Feedback is not configured");
        var values = new Dictionary<string, string> { ["kind"] = kind, ["message"] = message, ["contact"] = contact, ["system"] = system };
        var form = new List<KeyValuePair<string, string>>();
        foreach (var (name, entry) in cfg.Fields)
            if (values.TryGetValue(name, out var v) && !string.IsNullOrEmpty(v))
                form.Add(new(entry, v));

        using var resp = await Http.PostAsync($"https://docs.google.com/forms/d/e/{cfg.FormId}/formResponse",
            new FormUrlEncodedContent(form));
        resp.EnsureSuccessStatusCode();
        _lastSent = DateTime.UtcNow;
    }
}
