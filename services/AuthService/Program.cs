using AuthService.Data;
using AuthService.Endpoints;
using Microsoft.EntityFrameworkCore;
using Shared.Auth;
using Shared.Errors;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddJwtAuthentication(builder.Configuration);
builder.Services.AddSingleton<JwtTokenFactory>();
builder.Services.AddDbContext<AuthDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("AuthDb")));
builder.Services.AddCors(options =>
    options.AddDefaultPolicy(policy => policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
    await db.Database.EnsureCreatedAsync();
    await AuthDbSeeder.SeedAsync(db);
}

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "auth-service" }));
AuthEndpoints.Map(app);

app.Run();

public partial class Program;
