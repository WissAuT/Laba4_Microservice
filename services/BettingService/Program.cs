using BettingService.Clients;
using BettingService.Consumers;
using BettingService.Data;
using BettingService.Endpoints;
using BettingService.Services;
using Microsoft.EntityFrameworkCore;
using Shared.Auth;
using Shared.Errors;
using Shared.Messaging;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddJwtAuthentication(builder.Configuration);
builder.Services.Configure<InternalApiOptions>(builder.Configuration.GetSection(InternalApiOptions.SectionName));
builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddSingleton<IEventBus, RabbitMqEventBus>();
builder.Services.AddDbContext<BettingDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("BettingDb")));
builder.Services.AddScoped<IBetRepository, BetRepository>();
builder.Services.AddScoped<BetService>();
builder.Services.AddHostedService<BetSettlementConsumer>();

var internalKey = builder.Configuration["InternalApi:Key"] ?? "dev-internal-key-change-me";
builder.Services.AddHttpClient<IRaceServiceClient, RaceServiceClient>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Services:RaceService"] ?? "http://localhost:5101");
    client.DefaultRequestHeaders.TryAddWithoutValidation(InternalApiKeyMiddleware.HeaderName, internalKey);
});
builder.Services.AddHttpClient<IPayoutServiceClient, PayoutServiceClient>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Services:PayoutService"] ?? "http://localhost:5104");
    client.DefaultRequestHeaders.TryAddWithoutValidation(InternalApiKeyMiddleware.HeaderName, internalKey);
});

builder.Services.AddCors(options =>
    options.AddDefaultPolicy(policy => policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<BettingDbContext>();
    await db.Database.EnsureCreatedAsync();
}

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "betting-service" }));
BetEndpoints.Map(app);

app.Run();

public partial class Program;
