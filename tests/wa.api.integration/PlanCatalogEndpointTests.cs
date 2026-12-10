using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Testcontainers.Azurite;
using Testcontainers.MsSql;
using wa.application.Limits;
using wa.domain;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>
/// US-066-01 (FR-066-1, D-33, TA-4.2#34): GET /api/v1/plans on the real host — anonymous, Free/Pro/Business with Limits Registry values and PlanPrice.Read prices,
/// no Stripe id, null amounts without a price, labelled per-seat price, no-store. Rows are changed before the first request (fresh host → cold caches).
/// </summary>
public class PlanCatalogEndpointTests : IAsyncLifetime
{
    private const string TestSecret = "test-jwt-secret";

    private AzuriteContainer _azurite = null!;
    private MsSqlContainer _sql = null!;
    private DbContextOptions<WaDbContext> _options = null!;
    private WaDbContext _db = null!;
    private TestFactory _factory = null!;

    public async Task InitializeAsync()
    {
        _azurite = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:3.37.0").Build();
        await _azurite.StartAsync();
        var port = _azurite.GetMappedPublicPort(AzuriteBuilder.BlobPort);
        var accountUrl = new Uri($"http://127.0.0.1:{port}/{AzuriteBuilder.AccountName}");

        Environment.SetEnvironmentVariable("Wa__Blob__AccountUrl", accountUrl.ToString());
        Environment.SetEnvironmentVariable("Wa__Blob__AccountKey", AzuriteBuilder.AccountKey);
        Environment.SetEnvironmentVariable("Wa__Jwt__Secret", TestSecret);
        Environment.SetEnvironmentVariable("Wa__Url__Public", "http://localhost:5173");
        Environment.SetEnvironmentVariable("Wa__ServiceBus__ConnectionString", "Endpoint=" + accountUrl + ";SharedAccessKeyName=Dummy;SharedAccessKey=dummy");

        _sql = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
        await _sql.StartAsync();
        var connString = _sql.GetConnectionString();
        Environment.SetEnvironmentVariable("ConnectionStrings__WaDb", connString);

        _options = new DbContextOptionsBuilder<WaDbContext>().UseSqlServer(connString).Options;
        _db = new WaDbContext(_options);
        await _db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        if (_factory is not null) await _factory.DisposeAsync();
        await _db.DisposeAsync();
        await _sql.DisposeAsync();
        await _azurite.DisposeAsync();
    }

    [Fact]
    public async Task Get_Anonymous_ReturnsFreeProBusinessWithLimitsAndPrices() // AC-066-1.1 / AC-066-1.2
    {
        var (status, _, doc) = await GetAsync();

        Assert.Equal(HttpStatusCode.OK, status);
        var plans = doc.RootElement.GetProperty("plans").EnumerateArray().ToList();
        Assert.Equal(new[] { "free", "pro", "business" }, plans.Select(p => p.GetProperty("code").GetString()));

        var readDb = new AppDbContextFactory(_options);
        var provider = new LimitsProvider(
            new PlansCache(new PlansStore(readDb), TimeSpan.Zero, () => DateTimeOffset.UtcNow),
            new FlagsCache(new FlagsStore(readDb), TimeSpan.Zero, () => DateTimeOffset.UtcNow));
        foreach (var plan in plans)
        {
            var code = plan.GetProperty("code").GetString()!;
            var expected = await provider.Resolve(code, CancellationToken.None);
            var limits = plan.GetProperty("limits");
            Assert.Equal(expected.MaxTransferSize, limits.GetProperty("maxTransferSize").GetInt64());
            Assert.Equal(expected.MaxSingleFile, limits.GetProperty("maxSingleFile").GetInt64());
            Assert.Equal(expected.StorageQuota, limits.GetProperty("storageQuota").GetInt64());
            Assert.Equal(expected.RetentionDays, limits.GetProperty("retentionDays").GetInt32());
            Assert.Equal(expected.MaxEmails, limits.GetProperty("maxEmails").GetInt32());
            AssertNullableInt(expected.IsMaxDownloadsInfinite() ? null : expected.MaxDownloads, limits.GetProperty("maxDownloads"));
            AssertNullableInt(expected.IsActiveTransfersMaxInfinite() ? null : expected.ActiveTransfersMax, limits.GetProperty("activeTransfersMax"));
        }

        var proRow = await _db.Set<Plan>().AsNoTracking().SingleAsync(p => p.Code == "pro");
        var proPrice = PlanPrice.Read(proRow);
        var price = plans[1].GetProperty("price");
        Assert.Equal(proPrice.Currency, price.GetProperty("currency").GetString());
        Assert.Equal(proPrice.For(BillingInterval.Monthly).Amount, price.GetProperty("monthly").GetInt64());
        Assert.Equal(proPrice.For(BillingInterval.Annual).Amount, price.GetProperty("annual").GetInt64());
    }

    [Fact]
    public async Task Get_LimitFlagEdited_ShowsRegistryValue() // AC-066-1.2
    {
        var flag = await _db.Set<FeatureFlag>().SingleAsync(f => f.Key == "limits.pro.retentionDays");
        flag.Value = "45";
        flag.UpdatedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        var (_, _, doc) = await GetAsync();

        var pro = doc.RootElement.GetProperty("plans").EnumerateArray().Single(p => p.GetProperty("code").GetString() == "pro");
        Assert.Equal(45, pro.GetProperty("limits").GetProperty("retentionDays").GetInt32());
    }

    [Fact]
    public async Task Get_StripeIdsSet_NeverInBody() // AC-066-1.3
    {
        var pro = await _db.Set<Plan>().SingleAsync(p => p.Code == "pro");
        pro.PriceJson = pro.PriceJson.Replace("\"stripePriceId\":null", "\"stripePriceId\":\"price_1TestPro\"");
        Assert.Contains("price_1TestPro", pro.PriceJson);
        await _db.SaveChangesAsync();

        var (_, body, _) = await GetAsync();

        Assert.DoesNotContain("price_1TestPro", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("stripe", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("email\"", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("userId", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Get_PlanWithoutPrice_AmountsNull() // EC-066-1.1
    {
        var business = await _db.Set<Plan>().SingleAsync(p => p.Code == "business");
        business.PriceJson = "null"; // JSON null = no price data (EC-066-1.1)
        await _db.SaveChangesAsync();

        var (_, _, doc) = await GetAsync();

        var plans = doc.RootElement.GetProperty("plans").EnumerateArray().ToDictionary(p => p.GetProperty("code").GetString()!);
        var price = plans["business"].GetProperty("price");
        foreach (var key in new[] { "currency", "monthly", "annual", "perSeatMonthly" })
            Assert.Equal(JsonValueKind.Null, price.GetProperty(key).ValueKind);
        Assert.Equal(JsonValueKind.Number, plans["free"].GetProperty("price").GetProperty("monthly").ValueKind);
        Assert.Equal(JsonValueKind.Number, plans["pro"].GetProperty("price").GetProperty("monthly").ValueKind);
    }

    [Fact]
    public async Task Get_PerSeatPrice_Labelled() // EC-066-1.2
    {
        var businessRow = await _db.Set<Plan>().AsNoTracking().SingleAsync(p => p.Code == "business");
        var expectedSeat = PlanPrice.Read(businessRow).PerSeatMonthly;
        Assert.NotNull(expectedSeat);

        var (_, _, doc) = await GetAsync();

        var plans = doc.RootElement.GetProperty("plans").EnumerateArray().ToDictionary(p => p.GetProperty("code").GetString()!);
        var business = plans["business"].GetProperty("price");
        Assert.Equal(expectedSeat, business.GetProperty("perSeatMonthly").GetInt64());
        Assert.Equal("seat", business.GetProperty("billedPer").GetString());
        Assert.Equal("plan", plans["pro"].GetProperty("price").GetProperty("billedPer").GetString());
    }

    [Fact]
    public async Task Get_CacheControl_NoStore() // EC-066-1.3
    {
        _factory = new TestFactory();
        using var client = _factory.CreateClient();
        using var response = await client.GetAsync("/api/v1/plans");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
    }

    private static void AssertNullableInt(int? expected, JsonElement actual)
    {
        if (expected is null) Assert.Equal(JsonValueKind.Null, actual.ValueKind);
        else Assert.Equal(expected.Value, actual.GetInt32());
    }

    private async Task<(HttpStatusCode Status, string Body, JsonDocument Doc)> GetAsync()
    {
        _factory = new TestFactory();
        using var client = _factory.CreateClient();
        using var response = await client.GetAsync("/api/v1/plans"); // no cookie
        var body = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, body, JsonDocument.Parse(body));
    }

    private sealed class TestFactory : WebApplicationFactory<Program> { }
}
