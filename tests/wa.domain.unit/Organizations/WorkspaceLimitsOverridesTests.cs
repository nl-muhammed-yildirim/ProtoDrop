using System.Reflection;
using System.Text.Json.Serialization;

namespace wa.domain.unit.Organizations;

/// <summary>US-043-02 (FR-043-1, AC-043-5, EC-043-1, EC-043-5): parse and merge of workspace limit overrides.</summary>
public class WorkspaceLimitsOverridesTests
{
    private static LimitsRecord Plan() => new()
    {
        MaxTransferSize = 100,
        MaxSingleFile = 100,
        MaxZipSize = 200,
        RetentionDays = 7,
        GraceDays = 3,
        MaxDownloads = 9,
        MaxEmails = 20,
        StorageQuota = 500,
        ActiveTransfersMax = 20,
        MaxLogoSize = 11
    };

    private static WorkspaceLimitsOverrides Parse(string json)
    {
        Assert.True(WorkspaceLimitsOverrides.TryParse(json, out var o, out var error), error);
        return o;
    }

    [Fact]
    public void ToValues_OnlyPresentKeys_InKeyOrder()
    {
        var values = Parse("""{"storageQuota":7,"maxTransferSize":3,"retentionDays":2}""").ToValues();

        Assert.Equal(["maxTransferSize", "retentionDays", "storageQuota"], values.Keys);
        Assert.Equal([3L, 2L, 7L], values.Values);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{}")]
    public void ToJson_None_IsNull(string? json)
    {
        Assert.Null(Parse(json!).ToJson());
    }

    [Fact]
    public void ToJson_RoundTripsThroughTryParse()
    {
        var original = Parse("""{"maxTransferSize":1,"maxZipSize":2,"retentionDays":3,"storageQuota":4,"activeTransfersMax":-1}""");

        var json = original.ToJson();

        Assert.NotNull(json);
        var again = Parse(json);
        Assert.Equal(original.ToValues(), again.ToValues());
        Assert.Equal(json, again.ToJson());
    }

    [Theory]
    [InlineData("""{"maxEmails":5}""")]
    [InlineData("""{"foo":1}""")]
    [InlineData("""{"maxSingleFile":1}""")]
    public void TryParse_UnknownKey_Fails(string json)
    {
        Assert.False(WorkspaceLimitsOverrides.TryParse(json, out var o, out var error));
        Assert.Null(o);
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("[1]")]
    [InlineData("5")]
    [InlineData("\"x\"")]
    public void TryParse_NotObject_Fails(string json) => Assert.False(WorkspaceLimitsOverrides.TryParse(json, out _, out _));

    [Fact]
    public void TryParse_NotJson_Fails() => Assert.False(WorkspaceLimitsOverrides.TryParse("{nope", out _, out _));

    [Theory]
    [InlineData("""{"storageQuota":1.5}""")]
    [InlineData("""{"storageQuota":"10"}""")]
    [InlineData("""{"storageQuota":true}""")]
    [InlineData("""{"storageQuota":null}""")]
    public void TryParse_NonInteger_Fails(string json) => Assert.False(WorkspaceLimitsOverrides.TryParse(json, out _, out _));

    [Theory]
    [InlineData("""{"storageQuota":-1}""")]
    [InlineData("""{"maxTransferSize":-5}""")]
    [InlineData("""{"retentionDays":-1}""")]
    [InlineData("""{"activeTransfersMax":-2}""")]
    public void TryParse_Negative_Fails(string json) => Assert.False(WorkspaceLimitsOverrides.TryParse(json, out _, out _));

    [Fact]
    public void TryParse_ActiveTransfersMaxMinusOne_IsUnlimited() => Assert.Equal(-1, Parse("""{"activeTransfersMax":-1}""").ActiveTransfersMax);

    [Theory]
    [InlineData("""{"retentionDays":2147483648}""")]
    [InlineData("""{"activeTransfersMax":2147483648}""")]
    public void TryParse_IntKeyOverflow_Fails(string json) => Assert.False(WorkspaceLimitsOverrides.TryParse(json, out _, out _));

    [Fact]
    public void TryParse_DuplicateKey_Fails() => Assert.False(WorkspaceLimitsOverrides.TryParse("""{"storageQuota":1,"storageQuota":2}""", out _, out _));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void TryParse_NullOrBlank_IsNone(string? json)
    {
        Assert.True(WorkspaceLimitsOverrides.TryParse(json, out var o, out _));
        Assert.Equal(0, o.Count);
        Assert.False(o.DisablesSends);
    }

    [Fact]
    public void TryParse_ErrorText_NeverContainsValue()
    {
        Assert.False(WorkspaceLimitsOverrides.TryParse("""{"storageQuota":-987654}""", out _, out var error));
        Assert.DoesNotContain("987654", error);
        Assert.Contains("storageQuota", error);
    }

    [Fact]
    public void TryParse_AllKeys_AreRead()
    {
        var o = Parse("""{"maxTransferSize":1,"maxZipSize":2,"retentionDays":3,"storageQuota":4,"activeTransfersMax":5}""");
        Assert.Equal((1L, 2L, 3, 4L, 5), (o.MaxTransferSize!.Value, o.MaxZipSize!.Value, o.RetentionDays!.Value, o.StorageQuota!.Value, o.ActiveTransfersMax!.Value));
        Assert.Equal(5, o.Count);
    }

    [Fact]
    public void Keys_AreLimitsRecordWireNames()
    {
        var wire = typeof(LimitsRecord).GetProperties().Select(p => p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name).ToHashSet();
        Assert.Equal(5, WorkspaceLimitsOverrides.Keys.Count);
        Assert.All(WorkspaceLimitsOverrides.Keys, k => Assert.Contains(k, wire));
    }

    [Fact]
    public void ApplyTo_OnlyNamedKey_OthersInherit() // AC-043-5
    {
        var result = Parse("""{"storageQuota":900}""").ApplyTo(Plan());

        Assert.Equal(900, result.StorageQuota);
        Assert.Equal(100, result.MaxTransferSize);
        Assert.Equal(100, result.MaxSingleFile);
        Assert.Equal(7, result.RetentionDays);
        Assert.Equal(20, result.MaxEmails);
    }

    [Fact]
    public void ApplyTo_NoOverrides_CopiesEveryProperty_NewInstance()
    {
        var plan = Plan();
        var result = WorkspaceLimitsOverrides.None.ApplyTo(plan);

        Assert.NotSame(plan, result);
        foreach (var p in typeof(LimitsRecord).GetProperties().Where(p => p.CanRead && p.GetIndexParameters().Length == 0))
            Assert.Equal(p.GetValue(plan), p.GetValue(result));
    }

    [Fact]
    public void ApplyTo_MaxTransferSize_AlsoSetsMaxSingleFile() => Assert.Equal(777, Parse("""{"maxTransferSize":777}""").ApplyTo(Plan()).MaxSingleFile);

    [Theory]
    [InlineData(1000)]
    [InlineData(10)]
    public void ApplyTo_LooserOrStricterOverride_Wins(long value) // EC-043-1
    {
        Assert.Equal(value, Parse($$"""{"storageQuota":{{value}}}""").ApplyTo(Plan()).StorageQuota);
    }

    [Theory]
    [InlineData("maxTransferSize")]
    [InlineData("maxZipSize")]
    [InlineData("retentionDays")]
    [InlineData("storageQuota")]
    [InlineData("activeTransfersMax")]
    public void DisablesSends_TrueForAnyZero(string key)
    {
        Assert.True(Parse($$"""{"{{key}}":0}""").DisablesSends);
        Assert.False(Parse($$"""{"{{key}}":1}""").DisablesSends);
    }

    [Fact]
    public void Count_CountsPresentKeys() => Assert.Equal(2, Parse("""{"storageQuota":1,"retentionDays":2}""").Count);
}
