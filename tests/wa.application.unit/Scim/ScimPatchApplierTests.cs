using System.Text.Json;
using wa.application.UseCases.Scim;

namespace wa.application.unit.Scim;

// US-039-01 D5: the PATCH subset the Entra and Okta cycles send.
public class ScimPatchApplierTests
{
    private static readonly ScimUserWrite Base = new("ada@contoso.com", "x1", "Ada", "Ada", "Lovelace", "ada@contoso.com", true);

    private static ScimPatchOperation Op(string op, string? path, string? json = null) =>
        new(op, path, json is null ? null : JsonDocument.Parse(json).RootElement.Clone());

    [Fact]
    public void Replace_ActiveFalse_Deactivates() =>
        Assert.False(ScimPatchApplier.Apply(Base, [Op("replace", "active", "false")]).Active);

    [Fact]
    public void Replace_ActiveAsString_Accepted() =>
        Assert.False(ScimPatchApplier.Apply(Base, [Op("replace", "active", "\"False\"")]).Active);

    [Fact]
    public void Replace_PathLessObject_SetsEachKnownMember()
    {
        var w = ScimPatchApplier.Apply(Base, [Op("replace", null, "{\"displayName\":\"A. L.\",\"name\":{\"givenName\":\"A\"},\"active\":false}")]);

        Assert.Equal("A. L.", w.DisplayName);
        Assert.Equal("A", w.GivenName);
        Assert.Equal("Lovelace", w.FamilyName);
        Assert.False(w.Active);
    }

    [Fact]
    public void Add_WorkEmailFilterPath_SetsWorkEmail() =>
        Assert.Equal("new@contoso.com", ScimPatchApplier.Apply(Base, [Op("add", "emails[type eq \"work\"].value", "\"new@contoso.com\"")]).WorkEmail);

    [Fact]
    public void Remove_DisplayName_Clears() =>
        Assert.Null(ScimPatchApplier.Apply(Base, [Op("remove", "displayName")]).DisplayName);

    [Fact]
    public void Remove_UserName_IsMutability()
    {
        var ex = Assert.Throws<ScimRequestException>(() => ScimPatchApplier.Apply(Base, [Op("remove", "userName")]));
        Assert.Equal("mutability", ex.ScimType);
    }

    [Fact]
    public void Remove_WithoutPath_IsNoTarget()
    {
        var ex = Assert.Throws<ScimRequestException>(() => ScimPatchApplier.Apply(Base, [Op("remove", null)]));
        Assert.Equal("noTarget", ex.ScimType);
    }

    [Fact]
    public void Replace_ActiveWithBadValue_IsInvalidValue()
    {
        var ex = Assert.Throws<ScimRequestException>(() => ScimPatchApplier.Apply(Base, [Op("replace", "active", "42")]));
        Assert.Equal("invalidValue", ex.ScimType);
    }

    [Fact]
    public void UnknownPath_IsIgnored() =>
        Assert.Equal(Base, ScimPatchApplier.Apply(Base, [Op("replace", "title", "\"Dr\"")]));

    [Fact]
    public void Replace_UserNameTooLong_IsInvalidValue() =>
        Assert.Equal("invalidValue", Assert.Throws<ScimRequestException>(() =>
            ScimPatchApplier.Apply(Base, [Op("replace", "userName", JsonSerializer.Serialize(new string('a', 400)))])).ScimType);
}
