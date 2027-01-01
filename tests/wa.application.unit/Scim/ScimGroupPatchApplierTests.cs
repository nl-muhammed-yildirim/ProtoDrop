using System.Text.Json;
using wa.application.UseCases.Scim;

namespace wa.application.unit.Scim;

// US-039-02 G5: the group PATCH subset (RFC 7644 section 3.5.2) that Entra sends.
public class ScimGroupPatchApplierTests
{
    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();
    private static readonly Guid C = Guid.NewGuid();
    private static readonly ScimGroupWrite Base = new("Engineering", "x1", [A, B]);

    private static ScimPatchOperation Op(string op, string? path, string? json = null) =>
        new(op, path, json is null ? null : JsonDocument.Parse(json).RootElement.Clone());

    private static string Members(params Guid[] ids) => "[" + string.Join(",", ids.Select(i => $"{{\"value\":\"{i}\"}}")) + "]";

    [Fact]
    public void Add_Members_UnionsAndSkipsExisting()
    {
        var w = ScimGroupPatchApplier.Apply(Base, [Op("add", "members", Members(B, C))]);

        Assert.Equal([A, B, C], w.Members);
    }

    [Fact]
    public void Remove_MembersWithValue_Subtracts() =>
        Assert.Equal([B], ScimGroupPatchApplier.Apply(Base, [Op("remove", "members", Members(A, C))]).Members);

    [Fact]
    public void Remove_MembersWithoutValue_Clears() =>
        Assert.Empty(ScimGroupPatchApplier.Apply(Base, [Op("remove", "members")]).Members);

    [Fact]
    public void Remove_FilteredMember_RemovesThatOne() =>
        Assert.Equal([B], ScimGroupPatchApplier.Apply(Base, [Op("remove", $"members[value eq \"{A}\"]")]).Members);

    [Fact]
    public void Remove_FilteredMember_IsCaseAndSpaceTolerant() =>
        Assert.Equal([A], ScimGroupPatchApplier.Apply(Base, [Op("remove", $"Members[ VALUE  EQ  \"{B}\" ]")]).Members);

    [Fact]
    public void Remove_FilteredMember_WithBadId_IsInvalidValue()
    {
        var ex = Assert.Throws<ScimRequestException>(() => ScimGroupPatchApplier.Apply(Base, [Op("remove", "members[value eq \"nope\"]")]));

        Assert.Equal("invalidValue", ex.ScimType);
    }

    [Fact]
    public void Replace_Members_SetsExactly_EmptyAllowed()
    {
        Assert.Equal([C], ScimGroupPatchApplier.Apply(Base, [Op("replace", "members", Members(C))]).Members);
        Assert.Empty(ScimGroupPatchApplier.Apply(Base, [Op("replace", "members", "[]")]).Members);
    }

    [Fact]
    public void SeveralOps_ApplyInOrder()
    {
        var w = ScimGroupPatchApplier.Apply(Base, [Op("add", "members", Members(C)), Op("remove", "members", Members(A)), Op("replace", "displayName", "\"Platform\"")]);

        Assert.Equal([B, C], w.Members);
        Assert.Equal("Platform", w.DisplayName);
    }

    [Fact]
    public void Replace_PathLess_SetsEachKnownKey_CaseInsensitive()
    {
        var w = ScimGroupPatchApplier.Apply(Base, [Op("replace", null, $"{{\"DisplayName\":\"Ops\",\"externalId\":null,\"members\":{Members(C)}}}")]);

        Assert.Equal("Ops", w.DisplayName);
        Assert.Null(w.ExternalId);
        Assert.Equal([C], w.Members);
    }

    [Fact]
    public void PathIsCaseInsensitive_AndSchemaPrefixIsStripped()
    {
        var w = ScimGroupPatchApplier.Apply(Base, [Op("Replace".ToLowerInvariant(), "urn:ietf:params:scim:schemas:core:2.0:Group:DISPLAYNAME", "\"X\"")]);

        Assert.Equal("X", w.DisplayName);
    }

    [Fact]
    public void UnknownAttribute_IsIgnored() =>
        Assert.Equal(Base.Members, ScimGroupPatchApplier.Apply(Base, [Op("replace", "description", "\"x\"")]).Members);

    [Fact]
    public void MemberValueNotAGuid_IsInvalidValue()
    {
        var ex = Assert.Throws<ScimRequestException>(() => ScimGroupPatchApplier.Apply(Base, [Op("add", "members", "[{\"value\":\"abc\"}]")]));

        Assert.Equal("invalidValue", ex.ScimType);
    }

    [Fact]
    public void Remove_DisplayName_IsMutability() =>
        Assert.Equal("mutability", Assert.Throws<ScimRequestException>(() => ScimGroupPatchApplier.Apply(Base, [Op("remove", "displayName")])).ScimType);

    [Fact]
    public void Remove_WithoutPath_IsNoTarget() =>
        Assert.Equal("noTarget", Assert.Throws<ScimRequestException>(() => ScimGroupPatchApplier.Apply(Base, [Op("remove", null)])).ScimType);

    [Fact]
    public void BlankName_IsInvalidValue() =>
        Assert.Equal("invalidValue", Assert.Throws<ScimRequestException>(() => ScimGroupPatchApplier.Apply(Base, [Op("replace", "displayName", "\" \"")])).ScimType);

    [Fact]
    public void Add_PathLess_Members_UnionsWithExisting()
    {
        var w = ScimGroupPatchApplier.Apply(Base, [Op("add", null, $"{{\"members\":{Members(B, C)}}}")]);

        Assert.Equal([A, B, C], w.Members);
    }

    [Fact]
    public void Replace_PathLess_Members_Replaces() =>
        Assert.Equal([C], ScimGroupPatchApplier.Apply(Base, [Op("replace", null, $"{{\"members\":{Members(C)}}}")]).Members);

    [Fact]
    public void Add_PathLess_DisplayName_SetsName() =>
        Assert.Equal("Ops", ScimGroupPatchApplier.Apply(Base, [Op("add", null, "{\"displayName\":\"Ops\"}")]).DisplayName);

    [Fact]
    public void Remove_FilteredMember_WithSchemaPrefix_RemovesThatOne() =>
        Assert.Equal([B], ScimGroupPatchApplier.Apply(Base, [Op("remove", $"urn:ietf:params:scim:schemas:core:2.0:Group:members[value eq \"{A}\"]")]).Members);

    [Theory]
    [InlineData("members[display eq \"x\"]")]
    [InlineData("members[value eq")]
    [InlineData("members[value ne \"00000000-0000-0000-0000-000000000001\"]")]
    public void Remove_UnparseableMemberFilter_IsInvalidFilter(string path)
    {
        var ex = Assert.Throws<ScimRequestException>(() => ScimGroupPatchApplier.Apply(Base, [Op("remove", path)]));

        Assert.Equal(400, ex.Status);
        Assert.Equal("invalidFilter", ex.ScimType);
    }

    [Fact]
    public void Remove_FilteredMember_SpaceBeforeBracket_RemovesThatOne() =>
        Assert.Equal([B], ScimGroupPatchApplier.Apply(Base, [Op("remove", $"members [value eq \"{A}\"]")]).Members);

    [Theory]
    [InlineData("members [bogus")]
    [InlineData("members [display eq \"x\"]")]
    public void Remove_SpacedUnparseableMemberFilter_IsInvalidFilter(string path)
    {
        var ex = Assert.Throws<ScimRequestException>(() => ScimGroupPatchApplier.Apply(Base, [Op("remove", path)]));

        Assert.Equal(400, ex.Status);
        Assert.Equal("invalidFilter", ex.ScimType);
    }

    [Fact]
    public void RemoveThenAdd_SameMember_IsNetNoOp_NoDuplicate()
    {
        var result = ScimGroupPatchApplier.Apply(Base, [Op("remove", $"members[value eq \"{A}\"]"), Op("add", "members", Members(A))]);

        Assert.Equal(2, result.Members.Count);
        Assert.Equal(new HashSet<Guid> { A, B }, result.Members.ToHashSet());
    }

    [Fact]
    public void AddThenRemove_SameMember_LeavesItAbsent()
    {
        var result = ScimGroupPatchApplier.Apply(Base, [Op("add", "members", Members(C)), Op("remove", $"members[value eq \"{C}\"]")]);

        Assert.Equal([A, B], result.Members);
    }

    [Fact]
    public void CurrentIsNotChanged()
    {
        _ = ScimGroupPatchApplier.Apply(Base, [Op("replace", "members", Members(C))]);

        Assert.Equal([A, B], Base.Members);
    }
}
