using Microsoft.EntityFrameworkCore;
using RaceService.Data;
using RaceService.Endpoints;
using Shared.Auth;
using Shared.Errors;
using Shared.Messaging;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddJwtAuthentication(builder.Configuration);
builder.Services.Configure<InternalApiOptions>(builder.Configuration.GetSection(InternalApiOptions.SectionName));
builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddSingleton<IEventBus, RabbitMqEventBus>();
builder.Services.AddDbContext<RaceDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("RaceDb")));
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
    var db = scope.ServiceProvider.GetRequiredService<RaceDbContext>();
    await db.Database.EnsureCreatedAsync();
    await RaceDbSeeder.SeedAsync(db);
}

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "race-service" }));
RaceEndpoints.Map(app);

app.Run();

public partial class Program;
