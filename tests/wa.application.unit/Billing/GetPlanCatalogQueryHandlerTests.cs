using System.Text.Json;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.UseCases.Billing;
using wa.domain;

namespace wa.application.unit.Billing;

// US-066-01 (FR-066-1, D-33, TA-4.2#34): GetPlanCatalogQuery — Free/Pro/Business in catalogue order with effective limits and PlanPrice.Read prices.
public class GetPlanCatalogQueryHandlerTests
{
    private const string Limits = "{\"maxTransferSize\":5368709120,\"maxSingleFile\":5368709120,\"maxZipSize\":4294967296,\"retentionDays\":7,\"graceDays\":3,\"maxDownloads\":100,\"maxEmails\":20,\"storageQuota\":5368709120,\"activeTransfersMax\":20,\"maxLogoSize\":1048576}";
    private const string UnlimitedLimits = "{\"maxTransferSize\":5368709120,\"maxSingleFile\":5368709120,\"maxZipSize\":4294967296,\"retentionDays\":30,\"graceDays\":3,\"maxDownloads\":-1,\"maxEmails\":20,\"storageQuota\":5368709120,\"activeTransfersMax\":-1,\"maxLogoSize\":1048576}";
    private const string Features = "{\"ads\":false,\"scheduling\":true,\"analytics\":true,\"branding\":true,\"sso_scim\":false,\"collect\":true,\"albums\":true,\"sign\":true}";
    private const string FreePrice = "{\"currency\":\"USD\",\"monthly\":{\"amount\":0,\"stripePriceId\":null},\"annual\":{\"amount\":0,\"stripePriceId\":null},\"perSeatMonthly\":null}";
    private const string ProPrice = "{\"currency\":\"USD\",\"monthly\":{\"amount\":900,\"stripePriceId\":\"price_x\"},\"annual\":{\"amount\":9000,\"stripePriceId\":null},\"perSeatMonthly\":null}";
    private const string BusinessPrice = "{\"currency\":\"USD\",\"monthly\":{\"amount\":2900,\"stripePriceId\":null},\"annual\":{\"amount\":29000,\"stripePriceId\":null},\"perSeatMonthly\":1900}";

    private readonly StubPlansStore _plans = new();
    private readonly StubFlagsStore _flags = new();

    public GetPlanCatalogQueryHandlerTests()
    {
        _plans.Add(Plan("free", "Free", Limits, FreePrice));
        _plans.Add(Plan("pro", "Pro", Limits, ProPrice));
        _plans.Add(Plan("business", "Business", UnlimitedLimits, BusinessPrice));
    }

    [Fact]
    public async Task Handle_ReturnsPlansInCatalogOrder_WithRowPrices() // AC-066-1.1
    {
        var result = await RunAsync();

        Assert.Equal(new[] { "free", "pro", "business" }, result.Select(p => p.Code));
        Assert.Equal(new[] { "Free", "Pro", "Business" }, result.Select(p => p.Name));
        var pro = result.Single(p => p.Code == "pro");
        Assert.Equal("USD", pro.Price.Currency);
        var row = PlanPrice.Read(_plans.Rows["pro"]);
        Assert.Equal(row.Monthly.Amount, pro.Price.Monthly);
        Assert.Equal(row.Annual.Amount, pro.Price.Annual);
        Assert.Equal(0, result.Single(p => p.Code == "free").Price.Monthly);
    }

    [Fact]
    public async Task Handle_LimitOverrideFlag_IsReflected() // AC-066-1.2
    {
        _flags.Rows.Add(new FeatureFlag { Key = "limits.pro.retentionDays", Value = "45" });

        var result = await RunAsync();

        Assert.Equal(45, result.Single(p => p.Code == "pro").Limits.RetentionDays);
        Assert.Equal(7, result.Single(p => p.Code == "free").Limits.RetentionDays);
    }

    [Fact]
    public async Task Handle_UnlimitedSentinels_AreNull()
    {
        var business = (await RunAsync()).Single(p => p.Code == "business");

        Assert.Null(business.Limits.MaxDownloads);
        Assert.Null(business.Limits.ActiveTransfersMax);
    }

    [Fact]
    public async Task Handle_JsonNullPrice_AmountsNull() // EC-066-1.1
    {
        _plans.Rows["pro"].PriceJson = "null";

        var pro = (await RunAsync()).Single(p => p.Code == "pro");

        Assert.Equal(PlanCatalogPrice.None, pro.Price);
    }

    [Fact]
    public async Task Handle_PerSeatPrice_IsExposedAndLabelled() // EC-066-1.2
    {
        var result = await RunAsync();

        var business = result.Single(p => p.Code == "business");
        Assert.Equal(PlanPrice.Read(_plans.Rows["business"]).PerSeatMonthly, business.Price.PerSeatMonthly);
        Assert.Equal(PlanCatalogPrice.PerSeat, business.Price.BilledPer);
        Assert.Equal(PlanCatalogPrice.PerPlan, result.Single(p => p.Code == "pro").Price.BilledPer);
    }

    [Fact]
    public async Task Handle_GarbledPriceJson_Throws()
    {
        _plans.Rows["pro"].PriceJson = "{not json";

        await Assert.ThrowsAnyAsync<JsonException>(RunAsync);
    }

    [Fact]
    public void ResultTypes_HaveNoStripeOrUserMember() // AC-066-1.3
    {
        var types = new[] { typeof(PlanCatalogItem), typeof(PlanCatalogPrice), typeof(PlanCatalogLimits) };
        var names = types.SelectMany(t => t.GetProperties().Select(p => p.Name)).ToList();

        Assert.NotEmpty(names);
        foreach (var name in names)
        {
            Assert.DoesNotContain("Stripe", name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("User", name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Email", name.Replace("MaxEmails", string.Empty, StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase);
            Assert.False(name.EndsWith("Id", StringComparison.Ordinal), $"Property '{name}' looks like an id.");
        }
    }

    private async Task<IReadOnlyList<PlanCatalogItem>> RunAsync()
    {
        var ttl = TimeSpan.FromSeconds(30);
        var plansCache = new PlansCache(_plans, ttl, () => DateTimeOffset.UtcNow);
        var flagsCache = new FlagsCache(_flags, ttl, () => DateTimeOffset.UtcNow);
        var handler = new GetPlanCatalogQueryHandler(
            new StubCatalog(["free", "pro", "business"]), plansCache,
            new LimitsProvider(plansCache, flagsCache));
        return await handler.Handle(new GetPlanCatalogQuery(), CancellationToken.None);
    }

    private static Plan Plan(string code, string name, string limitsJson, string priceJson) =>
        new() { Code = code, Name = name, LimitsJson = limitsJson, FeaturesJson = Features, PriceJson = priceJson };

    private sealed class StubPlansStore : IPlansStore
    {
        public Dictionary<string, Plan> Rows { get; } = new();

        public void Add(Plan plan) => Rows[plan.Code] = plan;

        public Task<Plan> GetAsync(string planCode, CancellationToken cancellationToken) =>
            Rows.TryGetValue(planCode, out var plan) ? Task.FromResult(plan) : throw new PlanUnknownException(planCode);

        public Task<Plan?> GetByIdAsync(Guid planId, CancellationToken cancellationToken) => Task.FromResult<Plan?>(null);
    }

    private sealed class StubFlagsStore : IFlagsStore
    {
        public List<FeatureFlag> Rows { get; } = new();

        public Task<IReadOnlyList<FeatureFlag>> GetAllAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FeatureFlag>>(Rows);
    }

    private sealed class StubCatalog(IReadOnlyList<string> codes) : IPlanCatalogStore
    {
        public Task<IReadOnlyList<string>> ListCodesAsync(CancellationToken cancellationToken) => Task.FromResult(codes);
    }
}
