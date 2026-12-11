var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "payment-gateway-mock" }));

app.MapPost("/payments", (PaymentRequest request, HttpContext httpContext) =>
{
    var simulateFailure = httpContext.Request.Headers["X-Simulate-Payment-Failure"].ToString();
    var declinedByAmount = request.Amount % 1m == 0.99m;
    var declined = declinedByAmount ||
                   string.Equals(simulateFailure, "true", StringComparison.OrdinalIgnoreCase);

    if (declined)
    {
        return Results.Json(new
        {
            paymentId = request.PaymentId,
            status = "FAILED",
            reason = "CARD_DECLINED",
            amount = request.Amount
        }, statusCode: StatusCodes.Status402PaymentRequired);
    }

    return Results.Ok(new
    {
        paymentId = request.PaymentId,
        status = "SUCCEEDED",
        amount = request.Amount,
        currency = request.Currency,
        processedAt = DateTimeOffset.UtcNow
    });
});

app.Run();

public sealed record PaymentRequest(
    string PaymentId,
    Guid UserId,
    decimal Amount,
    string Currency,
    string PaymentMethod);

public partial class Program;
