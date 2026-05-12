namespace LogInsight.Services;

public class ApiKeyAuthMiddleware
{
    private readonly RequestDelegate _next;
    private readonly string? _apiKey;
    private static readonly PathString[] PublicPaths =
    [
        "/swagger",
        "/health"
    ];

    public ApiKeyAuthMiddleware(RequestDelegate next, IConfiguration configuration)
    {
        _next = next;
        _apiKey = configuration.GetValue<string>("MercadoPublicoApi:ApiAuthKey");
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (string.IsNullOrWhiteSpace(_apiKey)
            || context.Request.Method == "OPTIONS")
        {
            await _next(context);
            return;
        }

        foreach (var publicPath in PublicPaths)
        {
            if (context.Request.Path.StartsWithSegments(publicPath, StringComparison.OrdinalIgnoreCase))
            {
                await _next(context);
                return;
            }
        }

        if (!context.Request.Headers.TryGetValue("X-Api-Key", out var headerValue)
            || !string.Equals(headerValue, _apiKey, StringComparison.Ordinal))
        {
            context.Response.StatusCode = 401;
            context.Response.Headers.Append("WWW-Authenticate", "ApiKey");
            await context.Response.WriteAsJsonAsync(new { message = "API key inválida o ausente." });
            return;
        }

        await _next(context);
    }
}
