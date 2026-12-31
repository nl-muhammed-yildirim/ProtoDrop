using Microsoft.Extensions.Configuration;

namespace wa.application.UseCases.Sso;

/// <summary>Reads the two base URLs of the SSO flow from configuration (<c>Wa:Url:Api</c>, <c>Wa:Url:Public</c>); both keys already exist.</summary>
internal static class SsoConfigUrls
{
    /// <summary>Gets <c>Wa:Url:Api</c>, or the local default.</summary>
    /// <param name="configuration">Application configuration.</param>
    /// <returns>The API base URL.</returns>
    internal static string Api(IConfiguration configuration) =>
        string.IsNullOrWhiteSpace(configuration["Wa:Url:Api"]) ? "http://localhost:8080" : configuration["Wa:Url:Api"]!;

    /// <summary>Gets <c>Wa:Url:Public</c>, or the local default.</summary>
    /// <param name="configuration">Application configuration.</param>
    /// <returns>The SPA base URL.</returns>
    internal static string Public(IConfiguration configuration) =>
        string.IsNullOrWhiteSpace(configuration["Wa:Url:Public"]) ? "http://localhost:5173" : configuration["Wa:Url:Public"]!;
}
