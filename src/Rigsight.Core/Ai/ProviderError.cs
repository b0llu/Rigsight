using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Rigsight.Core.Ai;

/// <summary>
/// What a service sent instead of an answer, for someone's own key (issue #19): its own message and code, kept as it sent
/// them, so the person sees the real reason (no credit, a model that's gone) and not RigSight's guess at it.
/// <para>
/// The services don't agree on the shape: {"error":{"message","code"}} (OpenAI, Groq, DeepSeek, OpenRouter), the same in a
/// list (Gemini's chat), "error" as plain text (xAI), "detail" (Mistral, FastAPI servers), "message" at the top (Mistral).
/// Reading one shape as another used to throw and came out as "check your internet connection".
/// </para>
/// </summary>
public sealed partial record ProviderError(int Status, string? Message, string? Code)
{
    /// <summary>The longest reply shown; the rest is in the log.</summary>
    internal const int LongestShown = 400;

    /// <summary>Every code and type it gave, for telling the few certain reasons apart.</summary>
    private IReadOnlySet<string> Codes { get; init; } = new HashSet<string>();

    /// <summary>Reads a reply. The key never stays in it: a server of their own may send it back whole.</summary>
    public static ProviderError Read(int status, string body, string key)
    {
        string? message = null, code = null;
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        JsonNode? root = null;
        bool json = true;
        try { root = JsonNode.Parse(body); } catch (JsonException) { json = false; }
        if (root is JsonArray { Count: > 0 } list) root = list[0];
        if (root is JsonObject o)
        {
            var err = o["error"] as JsonObject ?? o;
            message = Text(err["message"]) ?? Text(o["error"]) ?? Text(o["message"]) ?? Detail(o["detail"]) ?? Detail((o["message"] as JsonObject)?["detail"]);
            // Gemini's "code" repeats the HTTP number; its word for it is "status".
            foreach (string name in (string[])["code", "status", "type"])
                foreach (var from in (JsonObject[])[err, o])
                    if (Text(from[name]) is { } word && word.Any(char.IsLetter) && word != "error")
                    {
                        codes.Add(word);
                        code ??= word;
                    }
            if (status == 0 && OwnKey.Num(err["code"]) is >= 400 and < 600 and var number) status = (int)number;
            // Gemini's finer reason ("API_KEY_INVALID") is in its details.
            foreach (var d in err["details"] as JsonArray ?? [])
                if (Text((d as JsonObject)?["reason"]) is { } reason) codes.Add(reason);
            // OpenRouter passes a provider's refusal on as "Provider returned error", with the provider's words beside it.
            if (err["metadata"] is JsonObject meta && Text(meta["raw"]) is { } raw)
            {
                var inner = Read(status, raw, key);
                if (inner.Message is { } said)
                {
                    message = Text(meta["provider_name"]) is { } who ? $"{who}: {said}" : said;
                    code = inner.Code ?? code;
                }
            }
        }
        else if (root is JsonValue) message = Text(root);
        // Plain words ("Not Found") are its reply; a web page from something in between isn't.
        else if (!json && !body.TrimStart().StartsWith('<')) message = body;
        return new ProviderError(status, Clip(Redact(message, key)), Clip(Redact(code, key))) { Codes = codes };
    }

    /// <summary>A reply for the log: the key out, and not endless.</summary>
    public static string ForLog(string body, string key)
    {
        string clean = Redact(body, key) ?? "";
        return clean.Length <= 2000 ? clean : clean[..2000] + "…";
    }

    /// <summary>The key or the account is the trouble, so no other model would answer either.</summary>
    public bool WholeAccount => Status is 401 or 402
        || Has("invalid_api_key", "API_KEY_INVALID", "authentication_error", "credit_balance_exhausted", "insufficient_quota",
            "organization_spend_limit_exceeded", "project_spend_limit_exceeded", "organization_usage_limit_exceeded");

    /// <summary>RigSight's line, the service's own words, and its number and code, each on a line of its own.</summary>
    public string Say(string service, string? model = null, bool inSettings = false, bool mayCollect = false) =>
        Reason(service, model, inSettings, mayCollect) + "\n" + Reply(service);

    /// <summary>The service's own words, then its number and code ("OpenAI replied “…”" and "Error 429, credit_balance_exhausted").</summary>
    public string Reply(string service)
    {
        string name = NameOf(service);
        string marks = string.Join(", ", new[] { Status > 0 ? Status.ToString(CultureInfo.InvariantCulture) : null, Code }.Where(m => m is not null));
        string said = Message is { } words ? Lang.T($"{name} replied “{words}”") : Lang.T($"{name} gave no reason.");
        return marks.Length > 0 ? said + "\n" + Lang.T($"Error {marks}") : said;
    }

    /// <summary>The key, the account or the question, where the code makes it certain; else only that it didn't answer.</summary>
    private string Reason(string service, string? model, bool inSettings, bool mayCollect)
    {
        bool own = service == OwnKey.CustomService;
        string name = NameOf(service);
        // Gemini's list calls every model "models/…".
        if (model is not null && model.StartsWith("models/", StringComparison.Ordinal)) model = model["models/".Length..];
        if (Status == 401 || Has("invalid_api_key", "API_KEY_INVALID", "authentication_error"))
            return own ? Lang.T("The server didn't accept this key. Check that it was copied in full.")
                : inSettings ? Lang.T($"{service} didn't accept this key. Check that it was copied in full, then press Connect again.")
                : Lang.T($"{service} didn't accept the API key. Check it in Settings › Ask RigSight.");
        if (!own && (Status == 402 || Has("credit_balance_exhausted"))) return Lang.T($"Your {service} account doesn't have enough credit for this.");
        if (!own && Has("organization_spend_limit_exceeded", "project_spend_limit_exceeded", "organization_usage_limit_exceeded"))
            return Lang.T($"Your {service} account has reached its spending limit.");
        // The broader word covers both, so both are said.
        if (!own && Has("insufficient_quota")) return Lang.T($"Your {service} account has no credit left, or has reached its spending limit.");
        // OpenRouter found the model but no provider the request or the account lets it use. Its reply points at its own
        // page, which can't help while RigSight asks for providers that don't collect data (issue #19).
        if (service == "OpenRouter" && model is not null && Message?.Contains("data policy", StringComparison.OrdinalIgnoreCase) == true)
        {
            string called = model switch { "openrouter/free" => "Free Models Router", "openrouter/auto" => "Auto Router", _ => model };
            return mayCollect ? Lang.T($"OpenRouter found no provider for {called} within your account's privacy settings.") + " " + AccountPolicyLine
                : Lang.T($"OpenRouter found no provider for {called}. RigSight asks for ones that don't collect your data.") + " " + Lang.T("Pick another model or change that in Settings › Ask RigSight.");
        }
        if (model is not null && (Status == 413 || Has("context_length_exceeded", "request_too_large")))
            return Lang.T($"This question and the records it needs are too big for {model} with this key. Pick another model in Settings › Ask RigSight.");
        if (model is not null && Has("model_not_found", "not_found_error", "NOT_FOUND"))
            return Lang.T($"{name} can't use {model} with this key. Pick another model in Settings › Ask RigSight.");
        if (!own && Has("rate_limit_exceeded", "rate_limit_error", "slow_down")) return Lang.T($"You've reached {service}'s rate limit.");
        return Lang.T($"{name} couldn't answer.");
    }

    /// <summary>Only the account's own privacy settings stand in the way: the line that sends them there.</summary>
    private static string AccountPolicyLine => Lang.T("Pick another model in Settings › Ask RigSight, or change them at OpenRouter.");

    /// <summary>A problem that OpenRouter's own privacy page can fix.</summary>
    public static bool IsAccountPolicy(string problem) => problem.Contains(AccountPolicyLine, StringComparison.Ordinal);

    private static string NameOf(string service) => service == OwnKey.CustomService ? Lang.T("Your server") : service;

    private bool Has(params string[] any) => any.Any(Codes.Contains);

    private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue(out string? s) && s.Trim().Length > 0 ? s : null;

    /// <summary>"detail" as text, or FastAPI's list of {"msg"}.</summary>
    private static string? Detail(JsonNode? node)
    {
        if (node is not JsonArray list) return Text(node);
        string all = string.Join("; ", list.Select(d => Text((d as JsonObject)?["msg"])).Where(m => m is not null));
        return all.Length > 0 ? all : null;
    }

    private static string? Redact(string? text, string key) =>
        text is null || key.Trim().Length < 4 ? text : text.Replace(key.Trim(), "…", StringComparison.OrdinalIgnoreCase);

    private static string? Clip(string? text)
    {
        if (text is null) return null;
        string one = Spaces().Replace(text, " ").Trim();
        if (one.Length == 0) return null;
        return one.Length <= LongestShown ? one : one[..LongestShown].TrimEnd() + "…";
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
