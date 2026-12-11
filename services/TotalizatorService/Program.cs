using Microsoft.EntityFrameworkCore;
using Shared.Auth;
using Shared.Errors;
using Shared.Messaging;
using TotalizatorService.Clients;
using TotalizatorService.Consumers;
using TotalizatorService.Data;
using TotalizatorService.Endpoints;
using TotalizatorService.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddJwtAuthentication(builder.Configuration);
builder.Services.Configure<InternalApiOptions>(builder.Configuration.GetSection(InternalApiOptions.SectionName));
builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddSingleton<IEventBus, RabbitMqEventBus>();
builder.Services.AddDbContext<TotalizatorDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("TotDb")));
builder.Services.AddScoped<PoolService>();
builder.Services.AddHostedService<TotalizatorConsumersHostedService>();

var internalKey = builder.Configuration["InternalApi:Key"] ?? "dev-internal-key-change-me";
builder.Services.AddHttpClient<RaceServiceClient>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Services:RaceService"] ?? "http://localhost:5101");
    client.DefaultRequestHeaders.TryAddWithoutValidation(InternalApiKeyMiddleware.HeaderName, internalKey);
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
    var db = scope.ServiceProvider.GetRequiredService<TotalizatorDbContext>();
    await db.Database.EnsureCreatedAsync();
}

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "totalizator-service" }));
PoolEndpoints.Map(app);

app.Run();

public partial class Program;
