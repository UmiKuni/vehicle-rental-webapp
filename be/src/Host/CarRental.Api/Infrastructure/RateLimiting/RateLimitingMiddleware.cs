using System.Globalization;
using System.Security.Claims;
using Microsoft.Extensions.Options;

namespace CarRental.Api.Infrastructure.RateLimiting;

internal enum RateLimitingPhase
{
    All = 0,
    PreAuth = 1,
    PostAuth = 2
}

internal sealed class RateLimitingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly IRateLimiter _rateLimiter;
    private readonly IOptionsMonitor<RateLimitingOptions> _options;
    private readonly RateLimitingPhase _phase;

    public RateLimitingMiddleware(
        RequestDelegate next,
        IRateLimiter rateLimiter,
        IOptionsMonitor<RateLimitingOptions> options,
        RateLimitingPhase phase = RateLimitingPhase.All)
    {
        _next = next;
        _rateLimiter = rateLimiter;
        _options = options;
        _phase = phase;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var opts = _options.CurrentValue;
        var method = context.Request.Method;
        if (!opts.Enabled || (!HttpMethods.IsPost(method) && !HttpMethods.IsGet(method) && !HttpMethods.IsDelete(method)))
        {
            await _next(context);
            return;
        }

        var path = (context.Request.Path.Value ?? string.Empty).TrimEnd('/');
        var match = MatchPolicy(method, path, opts, context, _phase);
        if (match is null)
        {
            await _next(context);
            return;
        }

        var (policyName, policy, partitionKey) = match.Value;
        var window = TimeSpan.FromSeconds(Math.Max(1, policy.WindowSeconds));
        var decision = await _rateLimiter.CheckAsync(
            policyName,
            partitionKey,
            policy.PermitLimit,
            window,
            context.RequestAborted);

        context.Response.Headers["X-RateLimit-Limit"] = decision.Limit.ToString(CultureInfo.InvariantCulture);
        context.Response.Headers["X-RateLimit-Remaining"] = decision.Remaining.ToString(CultureInfo.InvariantCulture);

        if (!decision.IsAllowed)
        {
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            context.Response.Headers.RetryAfter = decision.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
            await context.Response.WriteAsJsonAsync(new
            {
                type = "about:blank",
                title = "Too Many Requests",
                status = StatusCodes.Status429TooManyRequests,
                detail = "Rate limit exceeded. Please retry later.",
                errorCode = "rate_limit.exceeded"
            }, options: null, contentType: "application/problem+json", cancellationToken: context.RequestAborted);
            return;
        }

        await _next(context);
    }

    private static (string PolicyName, RateLimitPolicyOptions Policy, string PartitionKey)? MatchPolicy(
        string method,
        string path,
        RateLimitingOptions options,
        HttpContext context,
        RateLimitingPhase phase)
    {
        if (phase is RateLimitingPhase.All or RateLimitingPhase.PreAuth)
        {
            if (HttpMethods.IsPost(method))
            {
                if (path.Equals("/api/users/login", StringComparison.OrdinalIgnoreCase))
                    return ("auth-login", options.AuthLogin, $"ip:{ResolveClientIp(context)}");

                if (path.Equals("/api/users/register", StringComparison.OrdinalIgnoreCase))
                    return ("auth-register", options.AuthRegister, $"ip:{ResolveClientIp(context)}");

                if (path.Equals("/api/users/refresh", StringComparison.OrdinalIgnoreCase))
                    return ("auth-refresh", options.AuthRefresh, $"ip:{ResolveClientIp(context)}");

                if (path.Equals("/api/users/forgot-password", StringComparison.OrdinalIgnoreCase))
                    return ("auth-forgot-password", options.AuthForgotPassword, $"ip:{ResolveClientIp(context)}");

                if (path.Equals("/api/users/resend-verification", StringComparison.OrdinalIgnoreCase))
                    return ("auth-resend-verification", options.AuthResendVerification, $"ip:{ResolveClientIp(context)}");

                if (path.Equals("/api/users/reset-password", StringComparison.OrdinalIgnoreCase))
                    return ("auth-reset-password", options.AuthResetPassword, $"ip:{ResolveClientIp(context)}");

                if (path.Equals("/api/users/verify-email", StringComparison.OrdinalIgnoreCase))
                    return ("auth-verify-email", options.AuthVerifyEmail, $"ip:{ResolveClientIp(context)}");

                if (path.StartsWith("/api/users/oauth/", StringComparison.OrdinalIgnoreCase))
                    return ("auth-oauth", options.AuthOAuth, $"ip:{ResolveClientIp(context)}");

                if (path.Equals("/api/payments/webhook", StringComparison.OrdinalIgnoreCase)
                    || path.Equals("/api/payments/webhooks/stripe", StringComparison.OrdinalIgnoreCase)
                    || path.Equals("/api/payments/webhooks/paypal", StringComparison.OrdinalIgnoreCase)
                    || path.Equals("/api/payments/webhooks/transfer", StringComparison.OrdinalIgnoreCase))
                {
                    return ("payments-webhook", options.PaymentsWebhook, $"ip:{ResolveClientIp(context)}");
                }
            }

            if (HttpMethods.IsGet(method)
                && path.Equals("/api/payments/webhooks/vnpay", StringComparison.OrdinalIgnoreCase))
            {
                return ("payments-webhook", options.PaymentsWebhook, $"ip:{ResolveClientIp(context)}");
            }
        }

        if (phase is RateLimitingPhase.All or RateLimitingPhase.PostAuth)
        {
            if (HttpMethods.IsPost(method))
            {
                if (path.Equals("/api/bookings", StringComparison.OrdinalIgnoreCase))
                    return ("bookings-create", options.BookingsCreate, ResolveUserOrIpPartition(context));

                if (path.Equals("/api/payments/checkout", StringComparison.OrdinalIgnoreCase))
                    return ("payments-checkout", options.PaymentsCheckout, ResolveUserOrIpPartition(context));
            }

            if ((HttpMethods.IsPost(method) || HttpMethods.IsDelete(method))
                && path.StartsWith("/api/users/me/oauth/", StringComparison.OrdinalIgnoreCase))
            {
                return ("auth-oauth-link", options.AuthOAuthLink, ResolveUserOrIpPartition(context));
            }
        }

        return null;
    }

    private static string ResolveUserOrIpPartition(HttpContext context)
    {
        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        return !string.IsNullOrWhiteSpace(userId)
            ? $"user:{userId}"
            : $"ip:{ResolveClientIp(context)}";
    }

    private static string ResolveClientIp(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}
