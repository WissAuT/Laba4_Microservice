using System.Security.Claims;
using PayoutService.Contracts;
using PayoutService.Services;
using Shared.Auth;
using Shared.Errors;

namespace PayoutService.Endpoints;

public static class PayoutEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/v1/wallets/me", GetMyWalletAsync).RequireAuthorization().WithName("GetMyWallet");
        app.MapPost("/api/v1/wallets/topup", TopUpAsync).RequireAuthorization().WithName("TopUpWallet");

        app.MapPost("/internal/v1/wallets/hold", HoldAsync).WithName("HoldFunds");
        app.MapPost("/internal/v1/wallets/release", ReleaseAsync).WithName("ReleaseFunds");
        app.MapPost("/internal/v1/wallets/payout", PayoutAsync).WithName("CreditPayout");
    }

    private static async Task<IResult> GetMyWalletAsync(
        ClaimsPrincipal principal,
        WalletService walletService,
        CancellationToken cancellationToken)
        => Results.Ok(await walletService.GetWalletAsync(principal.GetUserId(), cancellationToken));

    private static async Task<IResult> TopUpAsync(
        TopUpRequest request,
        HttpContext httpContext,
        ClaimsPrincipal principal,
        WalletService walletService,
        CancellationToken cancellationToken)
    {
        var key = GetIdempotencyKey(httpContext);
        if (key is null)
        {
            return MissingIdempotencyKey();
        }

        var response = await walletService.TopUpAsync(principal.GetUserId(), request, key, cancellationToken);
        return Results.Created($"/api/v1/wallets/me", response);
    }

    private static async Task<IResult> HoldAsync(
        HoldRequest request,
        HttpContext httpContext,
        WalletService walletService,
        CancellationToken cancellationToken)
    {
        var key = GetIdempotencyKey(httpContext);
        if (key is null)
        {
            return MissingIdempotencyKey();
        }

        return Results.Ok(await walletService.HoldAsync(request, key, cancellationToken));
    }

    private static async Task<IResult> ReleaseAsync(
        ReleaseRequest request,
        HttpContext httpContext,
        WalletService walletService,
        CancellationToken cancellationToken)
    {
        var key = GetIdempotencyKey(httpContext);
        if (key is null)
        {
            return MissingIdempotencyKey();
        }

        return Results.Ok(await walletService.ReleaseAsync(request, key, cancellationToken));
    }

    private static async Task<IResult> PayoutAsync(
        PayoutRequest request,
        HttpContext httpContext,
        WalletService walletService,
        CancellationToken cancellationToken)
    {
        var key = GetIdempotencyKey(httpContext);
        if (key is null)
        {
            return MissingIdempotencyKey();
        }

        return Results.Ok(await walletService.CreditPayoutAsync(request, key, cancellationToken));
    }

    private static string? GetIdempotencyKey(HttpContext context)
    {
        var value = context.Request.Headers["Idempotency-Key"].ToString();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static IResult MissingIdempotencyKey()
        => ApiResults.Problem(400, "IDEMPOTENCY_KEY_REQUIRED", "Ошибка валидации",
            "Заголовок Idempotency-Key обязателен для финансовой операции.");
}
