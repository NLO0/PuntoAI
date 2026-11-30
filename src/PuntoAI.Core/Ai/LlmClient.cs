using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace PuntoAI.Core.Ai;

public sealed class LlmOptions
{
    public string BaseUrl { get; init; } = "";
    public string ApiKey { get; init; } = "";
    public string Model { get; init; } = "";
    public string[] FallbackModels { get; init; } = [];
    public double Temperature { get; init; }
    public int TimeoutSeconds { get; init; } = 30;
    public string ProxyUrl { get; init; } = "";
    public CorrectionMode Mode { get; init; } = CorrectionMode.WithGrammar;
    public string ExtraInstructions { get; init; } = "";
}

public sealed record CorrectionResult(string Text, string Model);

public sealed class LlmException : Exception
{
    /// <summary>Повторять запрос (лимиты, 5xx, сеть).</summary>
    public bool Retryable { get; }
    /// <summary>Нет смысла пробовать другие модели (ключ неверный и т.п.).</summary>
    public bool Fatal { get; }

    public LlmException(string message, bool retryable = false, bool fatal = false) : base(message)
    {
        Retryable = retryable;
        Fatal = fatal;
    }
}

/// <summary>Клиент для любого OpenAI-совместимого эндпоинта /chat/completions.</summary>
public sealed class LlmClient : IDisposable
{
    private readonly LlmOptions _o;
    private readonly HttpClient _http;

    public LlmClient(LlmOptions options)
    {
        _o = options;
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(10),
        };
        if (!string.IsNullOrWhiteSpace(options.ProxyUrl))
        {
            // Поддерживаются http://, https://, socks5://
            handler.Proxy = new WebProxy(options.ProxyUrl.Trim());
            handler.UseProxy = true;
        }
        _http = new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public async Task<CorrectionResult> CorrectAsync(string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_o.BaseUrl)) throw new LlmException("Не задан адрес API.", fatal: true);
        if (string.IsNullOrWhiteSpace(_o.Model)) throw new LlmException("Не задана модель.", fatal: true);

        var models = new List<string> { _o.Model };
        models.AddRange(_o.FallbackModels.Where(m => !string.IsNullOrWhiteSpace(m)).Select(m => m.Trim()));

        LlmException? last = null;
        foreach (var model in models.Distinct())
        {
            for (int attempt = 1; attempt <= 2; attempt++)
            {
                try
                {
                    var raw = await SendAsync(model, text, ct);
                    var clean = ResponseCleaner.Clean(raw, text);
                    if (string.IsNullOrWhiteSpace(clean)) throw new LlmException("Модель вернула пустой ответ.", retryable: true);
                    return new CorrectionResult(clean, model);
                }
                catch (LlmException ex) when (ex.Fatal)
                {
                    throw;
                }
                catch (LlmException ex)
                {
                    last = ex;
                    if (!ex.Retryable) break;
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    last = new LlmException("Превышено время ожидания ответа.", retryable: true);
                }
                catch (HttpRequestException ex)
                {
                    last = new LlmException("Сетевая ошибка: " + ex.Message, retryable: true);
                }
                if (attempt < 2) await Task.Delay(800, ct);
            }
        }
        throw last ?? new LlmException("Не удалось получить ответ от модели.");
    }

    private async Task<string> SendAsync(string model, string text, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["model"] = model,
            ["temperature"] = _o.Temperature,
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = PromptBuilder.System(_o.Mode, _o.ExtraInstructions) },
                new JsonObject { ["role"] = "user", ["content"] = PromptBuilder.User(text) },
            }
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, _o.BaseUrl.TrimEnd('/') + "/chat/completions")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
        };
        if (!string.IsNullOrWhiteSpace(_o.ApiKey))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _o.ApiKey.Trim());
        req.Headers.TryAddWithoutValidation("X-Title", "PuntoAI");

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, _o.TimeoutSeconds)));

        using var resp = await _http.SendAsync(req, cts.Token);
        var json = await resp.Content.ReadAsStringAsync(cts.Token);
        if (!resp.IsSuccessStatusCode) throw MapError(resp.StatusCode, json);

        try
        {
            var node = JsonNode.Parse(json);
            var content = node?["choices"]?[0]?["message"]?["content"]?.ToString();
            if (content == null) throw new LlmException("В ответе API нет текста.", retryable: true);
            return content;
        }
        catch (System.Text.Json.JsonException)
        {
            throw new LlmException("API вернул не JSON (проверьте адрес API).", retryable: true);
        }
    }

    private static LlmException MapError(HttpStatusCode code, string json)
    {
        string detail = "";
        try
        {
            var root = JsonNode.Parse(json);
            // Gemini иногда отвечает массивом [{"error": {...}}], другие сервисы — объектом {"error": {...}}
            var err = (root is JsonArray arr && arr.Count > 0 ? arr[0] : root)?["error"];
            detail = err?["message"]?.ToString() ?? "";
        }
        catch { /* не JSON */ }
        if (detail.Length == 0) detail = json.Trim();
        if (detail.Length > 300) detail = detail[..300] + "…";
        string suffix = detail.Length > 0 ? $" ({detail})" : "";

        return (int)code switch
        {
            401 or 403 => new LlmException($"Отказ в доступе ({(int)code}): проверьте API-ключ и доступность сервиса из вашего региона{suffix}", fatal: true),
            402 => new LlmException($"Недостаточно средств/лимита на аккаунте{suffix}", fatal: true),
            429 => new LlmException($"Превышен лимит бесплатного тарифа{suffix}", retryable: true),
            >= 500 => new LlmException($"Ошибка сервера {(int)code}{suffix}", retryable: true),
            _ => new LlmException($"Ошибка API {(int)code}{suffix}"),
        };
    }

    public void Dispose() => _http.Dispose();
}
