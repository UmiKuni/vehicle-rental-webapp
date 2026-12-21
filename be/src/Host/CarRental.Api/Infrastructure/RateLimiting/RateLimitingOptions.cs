using Microsoft.Extensions.Options;

namespace CarRental.Api.Infrastructure.RateLimiting;

public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    public bool Enabled { get; set; } = true;

    public RateLimitPolicyOptions AuthLogin { get; set; } = new() { PermitLimit = 10, WindowSeconds = 60 };

    public RateLimitPolicyOptions AuthRegister { get; set; } = new() { PermitLimit = 10, WindowSeconds = 60 };

    public RateLimitPolicyOptions AuthRefresh { get; set; } = new() { PermitLimit = 20, WindowSeconds = 60 };

    public RateLimitPolicyOptions AuthForgotPassword { get; set; } = new() { PermitLimit = 5, WindowSeconds = 60 };

    public RateLimitPolicyOptions AuthResendVerification { get; set; } = new() { PermitLimit = 5, WindowSeconds = 60 };

    public RateLimitPolicyOptions AuthResetPassword { get; set; } = new() { PermitLimit = 10, WindowSeconds = 60 };

    public RateLimitPolicyOptions AuthVerifyEmail { get; set; } = new() { PermitLimit = 10, WindowSeconds = 60 };

    public RateLimitPolicyOptions AuthOAuth { get; set; } = new() { PermitLimit = 10, WindowSeconds = 60 };

    public RateLimitPolicyOptions AuthOAuthLink { get; set; } = new() { PermitLimit = 10, WindowSeconds = 60 };

    public RateLimitPolicyOptions BookingsCreate { get; set; } = new() { PermitLimit = 20, WindowSeconds = 60 };

    public RateLimitPolicyOptions PaymentsCheckout { get; set; } = new() { PermitLimit = 20, WindowSeconds = 60 };

    public RateLimitPolicyOptions PaymentsWebhook { get; set; } = new() { PermitLimit = 120, WindowSeconds = 60 };
}

public sealed class RateLimitPolicyOptions
{
    public int PermitLimit { get; set; } = 20;

    public int WindowSeconds { get; set; } = 60;
}

internal sealed class RateLimitingOptionsValidator : IValidateOptions<RateLimitingOptions>
{
    public ValidateOptionsResult Validate(string? name, RateLimitingOptions options)
    {
        var failures = new List<string>();
        ValidatePolicy(nameof(options.AuthLogin), options.AuthLogin, failures);
        ValidatePolicy(nameof(options.AuthRegister), options.AuthRegister, failures);
        ValidatePolicy(nameof(options.AuthRefresh), options.AuthRefresh, failures);
        ValidatePolicy(nameof(options.AuthForgotPassword), options.AuthForgotPassword, failures);
        ValidatePolicy(nameof(options.AuthResendVerification), options.AuthResendVerification, failures);
        ValidatePolicy(nameof(options.AuthResetPassword), options.AuthResetPassword, failures);
        ValidatePolicy(nameof(options.AuthVerifyEmail), options.AuthVerifyEmail, failures);
        ValidatePolicy(nameof(options.AuthOAuth), options.AuthOAuth, failures);
        ValidatePolicy(nameof(options.AuthOAuthLink), options.AuthOAuthLink, failures);
        ValidatePolicy(nameof(options.BookingsCreate), options.BookingsCreate, failures);
        ValidatePolicy(nameof(options.PaymentsCheckout), options.PaymentsCheckout, failures);
        ValidatePolicy(nameof(options.PaymentsWebhook), options.PaymentsWebhook, failures);

        return failures.Count > 0 ? ValidateOptionsResult.Fail(failures) : ValidateOptionsResult.Success;
    }

    private static void ValidatePolicy(string name, RateLimitPolicyOptions? policy, List<string> failures)
    {
        if (policy is null)
        {
            failures.Add($"RateLimiting:{name} cannot be null.");
            return;
        }

        if (policy.PermitLimit <= 0)
            failures.Add($"RateLimiting:{name}:PermitLimit must be greater than 0.");

        if (policy.WindowSeconds <= 0)
            failures.Add($"RateLimiting:{name}:WindowSeconds must be greater than 0.");
    }
}
