using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using RaceService.Contracts;
using RaceService.Data;
using Shared.Auth;
using Shared.Json;
using Shared.Messaging;

namespace RaceService.Tests;

public sealed class RaceApiFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("InternalApi:Key", "test-key");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<RaceDbContext>();
            services.RemoveAll<DbContextOptions<RaceDbContext>>();
            services.RemoveAll<DbContextOptions>();
            services.RemoveAll<IDbContextOptionsConfiguration<RaceDbContext>>();
            services.AddDbContext<RaceDbContext>(options =>
                options.UseInMemoryDatabase("race-integration-tests"));

            services.RemoveAll<IEventBus>();
            services.AddSingleton<IEventBus, InMemoryEventBus>();
        });
    }

    public static string CreateToken(string role = "PLAYER")
    {
        var options = Options.Create(new JwtOptions
        {
            Issuer = "laba4-hipodrom",
            Audience = "laba4-clients",
            Key = "dev-only-super-secret-key-change-me-please-32",
            AccessTokenMinutes = 30
        });

        var factory = new JwtTokenFactory(options);
        var (token, _) = factory.CreateAccessToken(Guid.NewGuid(), "test-user", new[] { role });
        return token;
    }
}

public sealed class RaceApiTests : IClassFixture<RaceApiFactory>
{
    private readonly RaceApiFactory _factory;

    public RaceApiTests(RaceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task InternalGetRace_WithInternalKey_ReturnsRace()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Internal-Api-Key", "test-key");

        var response = await client.GetAsync("/internal/v1/races/101");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var race = await response.Content.ReadFromJsonAsync<RaceDetailDto>(JsonDefaults.Options);
        Assert.NotNull(race);
        Assert.Equal(101, race!.Id);
        Assert.Equal(3, race.Horses.Count);
    }

    [Fact]
    public async Task InternalGetRace_WithoutKey_Returns401()
    {
        var client = _factory.CreateClient();
        var response = await client.GetAsync("/internal/v1/races/101");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ListRaces_WithoutToken_Returns401()
    {
        var client = _factory.CreateClient();
        var response = await client.GetAsync("/api/v1/races");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ListRaces_WithPlayerToken_ReturnsSeededRaces()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", RaceApiFactory.CreateToken("PLAYER"));

        var response = await client.GetAsync("/api/v1/races");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var list = await response.Content.ReadFromJsonAsync<RaceListDto>(JsonDefaults.Options);
        Assert.NotNull(list);
        Assert.True(list!.Total >= 2);
        Assert.Contains(list.Items, x => x.Id == 101);
    }

    [Fact]
    public async Task CreateRace_WithJudgeToken_IsIdempotent()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", RaceApiFactory.CreateToken("JUDGE"));

        var body = new CreateRaceRequest(
            "Тестовый заезд",
            DateTimeOffset.UtcNow.AddHours(3),
            new[] { new HorseInput(501, "Альфа", 1), new HorseInput(502, "Бета", 2) });

        var first = new HttpRequestMessage(HttpMethod.Post, "/api/v1/races")
        {
            Content = JsonContent.Create(body, options: JsonDefaults.Options)
        };
        first.Headers.Add("Idempotency-Key", "race-key-integration");
        var firstResponse = await client.SendAsync(first);
        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);

        var second = new HttpRequestMessage(HttpMethod.Post, "/api/v1/races")
        {
            Content = JsonContent.Create(body, options: JsonDefaults.Options)
        };
        second.Headers.Add("Idempotency-Key", "race-key-integration");
        var secondResponse = await client.SendAsync(second);
        Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
    }

    [Fact]
    public async Task CreateRace_WithPlayerToken_Returns403()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", RaceApiFactory.CreateToken("PLAYER"));

        var body = new CreateRaceRequest(
            "Запрещённый заезд",
            DateTimeOffset.UtcNow.AddHours(3),
            new[] { new HorseInput(601, "Гамма", 1), new HorseInput(602, "Дельта", 2) });

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/races")
        {
            Content = JsonContent.Create(body, options: JsonDefaults.Options)
        };
        request.Headers.Add("Idempotency-Key", "race-key-forbidden");

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
