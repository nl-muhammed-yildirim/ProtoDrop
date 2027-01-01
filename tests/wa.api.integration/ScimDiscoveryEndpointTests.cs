using System.Net;
using wa.domain.Scim;

namespace wa.api.integration;

/// <summary>US-039-02 (FR-039-5, G9): the SCIM discovery documents and the SCIM-shaped catch-all, behind the bearer filter.</summary>
public class ScimDiscoveryEndpointTests : ScimIntegrationBase
{
    [Theory]
    [InlineData("/ServiceProviderConfig")]
    [InlineData("/ResourceTypes")]
    [InlineData("/Schemas")]
    public async Task Discovery_Is200_ScimContentType(string path)
    {
        var r = await ScimAsync(HttpMethod.Get, path);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("application/scim+json", r.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task ServiceProviderConfig_AdvertisesMaxCountFromProtocol()
    {
        using var json = await JsonOf(await ScimAsync(HttpMethod.Get, "/ServiceProviderConfig"));

        Assert.Equal(ScimProtocol.MaxCount, json.RootElement.GetProperty("filter").GetProperty("maxResults").GetInt32());
    }

    [Fact]
    public async Task UnknownSchemaId_Is404NoTarget()
    {
        var r = await ScimAsync(HttpMethod.Get, "/Schemas/urn:nope");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        using var json = await JsonOf(r);
        Assert.Equal("noTarget", json.RootElement.GetProperty("scimType").GetString());
    }

    [Fact]
    public async Task UnmappedPath_IsScim404_NotProblemJson()
    {
        var r = await ScimAsync(HttpMethod.Get, "/Nope");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.Equal("application/scim+json", r.Content.Headers.ContentType!.MediaType);
        using var json = await JsonOf(r);
        Assert.Equal("noTarget", json.RootElement.GetProperty("scimType").GetString());
    }

    [Fact]
    public async Task Discovery_WithoutBearer_Is401()
    {
        var r = await Client.GetAsync("/scim/acme-scim/ServiceProviderConfig");

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }
}
