using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

// How a key check went (CheckKeyAsync): usable, refused by Google, its free limit used up, or no answer.
public enum GeminiKeyCheck { Ok, Invalid, Quota, NoConnection }

// One function call the model made: the tool's name and its arguments.
public readonly struct BotToolCall
{
    public readonly string Name;
    public readonly JObject Args;

    public BotToolCall(string name, JObject args)
    {
        Name = name;
        Args = args ?? new JObject();
    }

    public string Text(string key) => Args.TryGetValue(key, out JToken value) && value.Type == JTokenType.String
        ? (string)value : null;

    public override string ToString() => $"{Name}({Args.ToString(Newtonsoft.Json.Formatting.None)})";
}

// What one request returned: the calls (empty when it failed or the model made none), the model that answered
// and how long it took.
public sealed class BotReply
{
    public readonly List<BotToolCall> Calls = new List<BotToolCall>();
    public bool Ok;
    public string Model;
    public float Seconds;
    public string Error;
    public string Trail;    // every attempt, e.g. "3.5 timeout, 3.5 ok" (Editor logs)
}

// Gemini generateContent over UnityWebRequest (async, never blocking: it must also run in WebGL later).
// Every request is built from scratch (stateless). Free tier, no model picker: the main model,
// retried once when it hangs, and the fallback on 429 or 503 (quotas are per model). Tool calls are forced (functionCallingConfig ANY).
// All bots share one rate counter, capped below the models' 15 RPM.
public static class GeminiClient
{
    public const string MainModel = "gemini-3.5-flash-lite";
    public const string FallbackModel = "gemini-3.1-flash-lite";
    private const string Endpoint = "https://generativelanguage.googleapis.com/v1beta/models/";

    // Shared quota (about 12 requests a minute for all bots together), kept per model because
    // Google's limits (15 RPM) are per model and the fallback adds capacity. The counts below are the main
    // model's, which every call tries first.
    public const int RequestsPerMinute = 12;
    private static readonly Queue<float> sent = new Queue<float>();
    private static readonly Queue<float> fallbackSent = new Queue<float>();

    private static string editorKey;
    private static bool editorKeyLoaded;
    // The key the host entered in the lobby's dialog: in memory only, for this page session (user requirement:
    // never stored on the device).
    private static string sessionKey;

    // The API key: the host's (SetSessionKey), else in the Editor the GEMINI_API_KEY environment variable or
    // the project's .env file (the local preview). Never serialized, logged or shown.
    public static string ApiKey => !string.IsNullOrEmpty(sessionKey) ? sessionKey : EditorKey;

    public static bool HasKey => !string.IsNullOrEmpty(ApiKey);
    public static bool HasSessionKey => !string.IsNullOrEmpty(sessionKey);

    public static void SetSessionKey(string value)
    {
        string key = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        // Limits are per Google project: another key may come with fresh ones.
        if (key != sessionKey)
            blockedUntil.Clear();
        sessionKey = key;
    }

    // Requests sent to Google (every attempt that went out, hung ones included), per model since the page
    // opened; LlmPlayers logs a match's share at its end.
    public static int MainRequests { get; private set; }
    public static int FallbackRequests { get; private set; }

    // A model that answered 429 with a retry delay is skipped until then (Time.realtimeSinceStartup): after
    // the daily limit (500 a day on the free tier, ~15 h until it resets) every call asked it first for nothing.
    private static readonly Dictionary<string, float> blockedUntil = new Dictionary<string, float>();

    private static bool Blocked(string model) =>
        blockedUntil.TryGetValue(model, out float until) && Time.realtimeSinceStartup < until;

    // Editor only: the .env key (the lobby's dialog starts with it filled in, masked); null in builds.
    public static string EditorKey
    {
        get
        {
            if (!editorKeyLoaded)
            {
                editorKeyLoaded = true;
                editorKey = LoadKey();
            }
            return editorKey;
        }
    }

    // Whether `key` works: asks for the main model's details (no generation, so no request quota is spent).
    public static async Task<GeminiKeyCheck> CheckKeyAsync(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return GeminiKeyCheck.Invalid;
        using var request = UnityWebRequest.Get(Endpoint + MainModel);
        request.SetRequestHeader("x-goog-api-key", key.Trim());
        request.timeout = 10;
        try
        {
            await request.SendWebRequest();
        }
        catch (Exception)
        {
            // Unity's awaiter does not throw on HTTP errors; anything here is a broken request.
        }
        long status = request.responseCode;
        if (status == 200)
            return GeminiKeyCheck.Ok;
        if (status == 429)
            return GeminiKeyCheck.Quota;
        if (status == 400 || status == 401 || status == 403 || status == 404)
            return GeminiKeyCheck.Invalid;
        return GeminiKeyCheck.NoConnection;
    }

    private static string LoadKey()
    {
#if UNITY_EDITOR
        string value = Environment.GetEnvironmentVariable("GEMINI_API_KEY");
        if (!string.IsNullOrWhiteSpace(value))
            return value.Trim();
        string path = System.IO.Path.Combine(System.IO.Directory.GetParent(Application.dataPath).FullName, ".env");
        if (!System.IO.File.Exists(path))
            return null;
        foreach (string raw in System.IO.File.ReadAllLines(path))
        {
            string line = raw.Trim();
            if (line.StartsWith("export "))
                line = line.Substring("export ".Length).TrimStart();
            if (!line.StartsWith("GEMINI_API_KEY="))
                continue;
            value = line.Substring("GEMINI_API_KEY=".Length).Trim().Trim('"', '\'');
            return value.Length > 0 ? value : null;
        }
#endif
        return null;
    }

    // Requests sent to the main model in the last minute.
    public static int SentLastMinute
    {
        get
        {
            Trim(Time.realtimeSinceStartup);
            return sent.Count;
        }
    }

    public static bool HasQuota => SentLastMinute < RequestsPerMinute;

    // Requests sent since `realtime` (Time.realtimeSinceStartup) within the last minute.
    public static int SentSince(float realtime)
    {
        Trim(Time.realtimeSinceStartup);
        int count = 0;
        foreach (float at in sent)
            if (at >= realtime)
                count++;
        return count;
    }

    private static void Trim(float now)
    {
        foreach (Queue<float> queue in new[] { sent, fallbackSent })
            while (queue.Count > 0 && now - queue.Peek() >= 60f)
                queue.Dequeue();
    }

    private static bool TryTakeQuota(string model)
    {
        float now = Time.realtimeSinceStartup;
        Trim(now);
        Queue<float> queue = model == MainModel ? sent : fallbackSent;
        if (queue.Count >= RequestsPerMinute)
            return false;
        queue.Enqueue(now);
        return true;
    }

    // Seconds until either model may take a request under the shared cap (0 when one may go now).
    public static float QuotaWait
    {
        get
        {
            float now = Time.realtimeSinceStartup;
            Trim(now);
            if (sent.Count < RequestsPerMinute || fallbackSent.Count < RequestsPerMinute)
                return 0f;
            return Mathf.Max(0f, 60f - (now - Mathf.Min(sent.Peek(), fallbackSent.Peek())));
        }
    }

    // Sends one request while time is left before `deadline` (Time.realtimeSinceStartup); never throws.
    // Measured: the main model answers in about 1 s or hangs for good, so a hung request (`mainTimeout`) is
    // sent to the main model once more (a fresh request usually answers at once); the fallback, slower
    // (often 5-9 s), comes last. A 429 on the main model goes straight to the fallback (quotas are per model).
    private static readonly string[] Attempts = { MainModel, MainModel, FallbackModel };

    public static async Task<BotReply> Generate(string system, string prompt, JArray tools, float deadline,
        int mainTimeout = 3)
    {
        var reply = new BotReply();
        float start = Time.realtimeSinceStartup;
        if (!HasKey)
        {
            reply.Error = "no API key";
            return reply;
        }
        string body = Body(system, prompt, tools);
        var trail = new List<string>();
        bool mainLimited = false;
        foreach (string model in Attempts)
        {
            if (model == MainModel && mainLimited)
                continue;
            if (Blocked(model))
            {
                reply.Error ??= "rate limited";
                trail.Add(Short(model) + " limited");
                mainLimited |= model == MainModel;
                continue;
            }
            float left = deadline - Time.realtimeSinceStartup;
            if (left < 1f)
            {
                reply.Error ??= "out of time";
                break;
            }
            if (!TryTakeQuota(model))
            {
                reply.Error = "shared quota used up";
                trail.Add(Short(model) + " capped");
                mainLimited |= model == MainModel;
                continue;
            }
            reply.Model = model;
            int timeout = model == MainModel ? mainTimeout : 8;
            if (model == MainModel)
                MainRequests++;
            else
                FallbackRequests++;
            var (status, text, error) = await Post(model, body, Mathf.Clamp(Mathf.FloorToInt(left), 1, timeout));
            if (status == 200 && text != null)
            {
                reply.Ok = Parse(text, reply.Calls, out string parseError);
                reply.Error = parseError;
                trail.Add(Short(model) + (reply.Ok ? " ok" : " bad reply"));
                break;
            }
            reply.Error = status > 0 ? $"HTTP {status}" : error;
            trail.Add(Short(model) + " " + (status > 0 ? status.ToString() : "timeout") + ErrorDetail(status, text, out float retry));
            if (status == 429 && retry > 0f)
                blockedUntil[model] = Time.realtimeSinceStartup + retry;
            mainLimited |= model == MainModel && status == 429;
            // Quotas are per model: the fallback adds capacity. Other errors (a bad request) would repeat.
            if (status != 429 && status != 503 && status != 0)
                break;
        }
        // Rough input size (about 4 characters a token), to tell a token-per-minute limit from a request limit.
        reply.Trail = string.Join(", ", trail) + $" (~{body.Length / 4000f:0.0}k tokens in)";
        reply.Seconds = Time.realtimeSinceStartup - start;
        return reply;
    }

    private static string Short(string model) => model == MainModel ? "3.5" : "3.1";

    // Which limit a 429 hit (the quota ids and values of its QuotaFailure, and the retry delay), or a 503's
    // message, as " [...]"; empty when the body says nothing useful. For the logs. `retry`: the delay Google
    // asks for, in seconds (0 when none).
    private static string ErrorDetail(long status, string text, out float retry)
    {
        retry = 0f;
        if ((status != 429 && status != 503) || string.IsNullOrEmpty(text))
            return "";
        try
        {
            var error = JObject.Parse(text)["error"];
            if (error == null)
                return "";
            var parts = new List<string>();
            if (error["details"] is JArray details)
                foreach (JToken detail in details)
                {
                    if (detail["violations"] is JArray violations)
                        foreach (JToken violation in violations)
                            parts.Add($"{violation["quotaId"]}={violation["quotaValue"]}");
                    if (detail["retryDelay"] != null)
                    {
                        string delay = detail["retryDelay"].ToString();
                        parts.Add("retry " + delay);
                        if (float.TryParse(delay.TrimEnd('s'), System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out float seconds))
                            retry = Mathf.Max(0f, seconds);
                    }
                }
            if (parts.Count == 0 && error["message"] != null)
                parts.Add(error["message"].ToString());
            return parts.Count > 0 ? " [" + string.Join("; ", parts) + "]" : "";
        }
        catch (Exception)
        {
            return "";
        }
    }

    private static string Body(string system, string prompt, JArray tools)
    {
        var body = new JObject
        {
            ["systemInstruction"] = new JObject { ["parts"] = new JArray(new JObject { ["text"] = system }) },
            ["contents"] = new JArray(new JObject
            {
                ["role"] = "user",
                ["parts"] = new JArray(new JObject { ["text"] = prompt }),
            }),
            ["tools"] = new JArray(new JObject { ["functionDeclarations"] = tools }),
            ["toolConfig"] = new JObject
            {
                ["functionCallingConfig"] = new JObject { ["mode"] = "ANY" },
            },
            ["generationConfig"] = new JObject
            {
                ["temperature"] = 1.0,
                ["thinkingConfig"] = new JObject { ["thinkingLevel"] = "minimal" },
            },
        };
        return body.ToString(Newtonsoft.Json.Formatting.None);
    }

    // Status 0 with an error when the request never got an HTTP answer (timeout, no connection).
    private static async Task<(long Status, string Text, string Error)> Post(string model, string body, int timeout)
    {
        using var request = new UnityWebRequest(Endpoint + model + ":generateContent", UnityWebRequest.kHttpVerbPOST);
        request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body)) { contentType = "application/json" };
        request.downloadHandler = new DownloadHandlerBuffer();
        request.SetRequestHeader("Content-Type", "application/json");
        request.SetRequestHeader("x-goog-api-key", ApiKey);
        request.timeout = timeout;
        try
        {
            await request.SendWebRequest();
        }
        catch (Exception)
        {
            // Unity's awaiter does not throw on HTTP errors; anything here is a broken request.
        }
        long status = request.responseCode;
        if (request.result == UnityWebRequest.Result.ConnectionError || status == 0)
            return (0, null, string.IsNullOrEmpty(request.error) ? "no answer" : request.error);
        return (status, request.downloadHandler?.text, request.error);
    }

    private static bool Parse(string text, List<BotToolCall> calls, out string error)
    {
        error = null;
        try
        {
            var root = JObject.Parse(text);
            var parts = root["candidates"]?[0]?["content"]?["parts"] as JArray;
            if (parts == null)
            {
                error = "no candidate";
                return false;
            }
            foreach (JToken part in parts)
                if (part["functionCall"] is JObject call && call["name"] != null)
                    calls.Add(new BotToolCall((string)call["name"], call["args"] as JObject));
            return true;
        }
        catch (Exception e)
        {
            error = "bad JSON: " + e.GetType().Name;
            return false;
        }
    }
}
