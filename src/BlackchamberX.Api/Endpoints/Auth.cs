using BlackchamberX.Infrastructure.Services;

namespace BlackchamberX.Api.Endpoints;

public static class AuthExtensions
{
    private const string Key = "clms.principal";

    /// <summary>Resolves "Authorization: Bearer &lt;session or clms_ API key&gt;" (or X-Api-Key or query token) on every request.</summary>
    public static IApplicationBuilder UseStudioAuthentication(this IApplicationBuilder app)
        => app.Use(async (ctx, next) =>
        {
            var header = ctx.Request.Headers.Authorization.ToString();
            var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : null;
            token ??= ctx.Request.Headers["X-Api-Key"].FirstOrDefault();
            token ??= ctx.Request.Headers["x-api-key"].FirstOrDefault();
            token ??= ctx.Request.Query["token"].FirstOrDefault();
            token ??= ctx.Request.Query["api_key"].FirstOrDefault();

            if (!string.IsNullOrWhiteSpace(token))
            {
                var auth = ctx.RequestServices.GetRequiredService<AuthService>();
                var principal = await auth.AuthenticateAsync(token, ctx.RequestAborted);
                if (principal is not null) ctx.Items[Key] = principal;
            }
            await next();
        });

    /// <summary>Returns the signed-in caller for this request.</summary>
    /// <remarks>How it works: Reads the principal that UseStudioAuthentication stored in HttpContext.Items; throws 401 when there is none. Purpose: Every protected endpoint calls it first, so anonymous requests are refused in one place.</remarks>
    public static StudioPrincipal Principal(this HttpContext ctx)
        => ctx.Items.TryGetValue(Key, out var p) && p is StudioPrincipal sp ? sp : throw StudioException.Unauthorized();
}
