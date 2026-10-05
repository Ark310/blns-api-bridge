using System.Security.Cryptography;
using System.Text;

// ApiBridge — a thin, transparent reverse proxy in front of the local Python
// BLNS adjudication engine (FastAPI on 127.0.0.1). This is the internet/LAN-
// facing front door; the Python engine stays localhost-only. The bridge forwards
// requests unchanged so the request/response contract stays identical to the engine.

var builder = WebApplication.CreateBuilder(args);

var engineBaseUrl = builder.Configuration["PythonEngine:BaseUrl"] ?? "http://127.0.0.1:8000";
var bridgeApiKey = builder.Configuration["Bridge:ApiKey"] ?? "";

// Named HttpClient to the engine. Long timeout: LLM/batch adjudications are slow.
builder.Services.AddHttpClient("engine", c =>
{
    c.BaseAddress = new Uri(engineBaseUrl);
    c.Timeout = TimeSpan.FromMinutes(20);
});

var app = builder.Build();

// --- API-key guard (enforced ONLY when Bridge:ApiKey is configured) ---
app.Use(async (ctx, next) =>
{
    if (!string.IsNullOrEmpty(bridgeApiKey))
    {
        var provided = ctx.Request.Headers["X-API-Key"].ToString();
        var ok = CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(provided), Encoding.UTF8.GetBytes(bridgeApiKey));
        if (!ok)
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await ctx.Response.WriteAsJsonAsync(new { detail = "Invalid or missing X-API-Key" });
            return;
        }
    }
    await next();
});

// --- transparent forward to the Python engine (no request/response bodies logged) ---
async Task<IResult> Forward(HttpContext ctx, IHttpClientFactory factory, HttpMethod method, string path)
{
    var client = factory.CreateClient("engine");
    var target = path + ctx.Request.QueryString;
    using var req = new HttpRequestMessage(method, target);

    if (method == HttpMethod.Post)
    {
        using var reader = new StreamReader(ctx.Request.Body);
        var body = await reader.ReadToEndAsync();
        req.Content = new StringContent(body, Encoding.UTF8, "application/json");
    }

    // Forward the API key downstream in case the engine also requires one.
    if (ctx.Request.Headers.TryGetValue("X-API-Key", out var key))
    {
        req.Headers.TryAddWithoutValidation("X-API-Key", key.ToString());
    }

    try
    {
        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ctx.RequestAborted);
        var content = await resp.Content.ReadAsStringAsync(ctx.RequestAborted);
        var contentType = resp.Content.Headers.ContentType?.ToString() ?? "application/json";
        return Results.Content(content, contentType, statusCode: (int)resp.StatusCode);
    }
    catch (TaskCanceledException)
    {
        return Results.Json(new { detail = "Upstream adjudication engine timed out." },
            statusCode: StatusCodes.Status504GatewayTimeout);
    }
    catch (HttpRequestException)
    {
        return Results.Json(new { detail = "Cannot reach the adjudication engine." },
            statusCode: StatusCodes.Status502BadGateway);
    }
}

// Whitelisted routes only (mirror the engine's public surface).
app.MapGet("/health", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Get, "/health"));
app.MapGet("/corpus/stats", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Get, "/corpus/stats"));
app.MapGet("/search", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Get, "/search"));
app.MapPost("/adjudicate", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Post, "/adjudicate"));
app.MapPost("/adjudicate/fast", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Post, "/adjudicate/fast"));
app.MapPost("/adjudicate/fastv2", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Post, "/adjudicate/fastv2"));
app.MapPost("/adjudicate/fastv3", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Post, "/adjudicate/fastv3"));
app.MapPost("/adjudicate/fastv4", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Post, "/adjudicate/fastv4"));
app.MapPost("/adjudicate/fastv4.1", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Post, "/adjudicate/fastv4.1"));
app.MapPost("/adjudicate/fastv4.2", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Post, "/adjudicate/fastv4.2"));
app.MapPost("/adjudicate/fastv4.3", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Post, "/adjudicate/fastv4.3"));
app.MapPost("/adjudicate/fastv4.4", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Post, "/adjudicate/fastv4.4"));
app.MapPost("/adjudicate/fastv4.5", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Post, "/adjudicate/fastv4.5"));
// Model tests: fastv4.4 run by a chosen model with thinking on (one route per model).
app.MapPost("/adjudicate/modeltest/qwen3-4b-thinking", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Post, "/adjudicate/modeltest/qwen3-4b-thinking"));
app.MapPost("/adjudicate/modeltest/deepseek-r1-8b", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Post, "/adjudicate/modeltest/deepseek-r1-8b"));
app.MapPost("/adjudicate/modeltest/gpt-oss-20b", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Post, "/adjudicate/modeltest/gpt-oss-20b"));
app.MapPost("/adjudicate/modeltest/gpt-oss-20b-high", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Post, "/adjudicate/modeltest/gpt-oss-20b-high"));
app.MapPost("/adjudicate/modeltest/qwen3-30b-a3b-thinking", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Post, "/adjudicate/modeltest/qwen3-30b-a3b-thinking"));
app.MapPost("/adjudicate/modeltest/modified-prompt-gpt-oss-20b", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Post, "/adjudicate/modeltest/modified-prompt-gpt-oss-20b"));
app.MapPost("/adjudicate/modeltest/qwen3-8b", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Post, "/adjudicate/modeltest/qwen3-8b"));
app.MapPost("/adjudicate/modeltest/modified-prompt-qwen3-8b", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Post, "/adjudicate/modeltest/modified-prompt-qwen3-8b"));
// FAST model tests (~5 s per AI call target): 5 cases, compact prompt, 4k window, short thinking.
app.MapPost("/adjudicate/modeltest/fast5-gpt-oss-20b-low", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Post, "/adjudicate/modeltest/fast5-gpt-oss-20b-low"));
app.MapPost("/adjudicate/modeltest/fast5-qwen3-8b-nothink", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Post, "/adjudicate/modeltest/fast5-qwen3-8b-nothink"));
app.MapPost("/adjudicate/modeltest/fast5v2-gpt-oss-20b-low", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Post, "/adjudicate/modeltest/fast5v2-gpt-oss-20b-low"));
// PATTERN model test: whitelisted pattern of the listed entity + analysts' notes (no field checks).
app.MapPost("/adjudicate/modeltest/pattern-gpt-oss-20b", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Post, "/adjudicate/modeltest/pattern-gpt-oss-20b"));
app.MapPost("/adjudicate/hybrid", (HttpContext c, IHttpClientFactory f) => Forward(c, f, HttpMethod.Post, "/adjudicate/hybrid"));

app.Run();
