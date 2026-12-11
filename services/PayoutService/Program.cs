using Microsoft.EntityFrameworkCore;
using PayoutService.Clients;
using PayoutService.Consumers;
using PayoutService.Data;
using PayoutService.Endpoints;
using PayoutService.Services;
using Shared.Auth;
using Shared.Errors;
using Shared.Messaging;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddJwtAuthentication(builder.Configuration);
builder.Services.Configure<InternalApiOptions>(builder.Configuration.GetSection(InternalApiOptions.SectionName));
builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddSingleton<IEventBus, RabbitMqEventBus>();
builder.Services.AddDbContext<PayoutDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("PayoutDb")));
builder.Services.AddScoped<WalletService>();
builder.Services.AddHostedService<PayoutConsumersHostedService>();

builder.Services.AddHttpClient<PaymentGatewayClient>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Services:PaymentGateway"] ?? "http://localhost:5106");
});

builder.Services.AddCors(options =>
    options.AddDefaultPolicy(policy => policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseMiddleware<InternalApiKeyMiddleware>();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<PayoutDbContext>();
    await db.Database.EnsureCreatedAsync();
    await PayoutDbSeeder.SeedAsync(db);
}

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "payout-service" }));
PayoutEndpoints.Map(app);

app.Run();

public partial class Program;
