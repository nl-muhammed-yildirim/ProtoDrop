using System.Globalization;

namespace wa.domain;

/// <summary>Normalizes the Entra identifiers an org admin types (US-038-01, D5). Pure and BCL-only.</summary>
public static class IdpIdentifiers
{
    private static readonly string[] MultiTenantAuthorities = ["common", "organizations", "consumers"];

    /// <summary>Normalizes a tenant id: a GUID becomes lowercase <c>D</c> format; otherwise the text after the last <c>@</c> must be a DNS name with at least one dot.</summary>
    /// <param name="input">Text as typed; may be null.</param>
    /// <param name="tenantId">The normalized tenant id; empty when the method returns false.</param>
    /// <returns>True when the input names one specific tenant.</returns>
    public static bool TryNormalizeTenantId(string? input, out string tenantId)
    {
        tenantId = string.Empty;
        var text = input?.Trim();
        if (string.IsNullOrEmpty(text)) return false;
        if (Guid.TryParse(text, out var guid))
        {
            tenantId = guid.ToString("D", CultureInfo.InvariantCulture);
            return tenantId.Length <= IdpConfig.TenantIdMaxLength;
        }

        text = text.ToLowerInvariant();
        var at = text.LastIndexOf('@');
        if (at >= 0) text = text[(at + 1)..];
        if (text.Length == 0 || text.Length > IdpConfig.TenantIdMaxLength) return false;
        if (Array.IndexOf(MultiTenantAuthorities, text) >= 0) return false;
        if (!text.Contains('.', StringComparison.Ordinal)) return false;
        foreach (var label in text.Split('.'))
        {
            if (label.Length == 0) return false;
            if (!label.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')) return false;
        }

        tenantId = text;
        return true;
    }

    /// <summary>Normalizes a client id: it must be a GUID; the result is lowercase <c>D</c> format.</summary>
    /// <param name="input">Text as typed; may be null.</param>
    /// <param name="clientId">The normalized client id; empty when the method returns false.</param>
    /// <returns>True when the input is a GUID.</returns>
    public static bool TryNormalizeClientId(string? input, out string clientId)
    {
        clientId = string.Empty;
        if (!Guid.TryParse(input?.Trim(), out var guid)) return false;
        clientId = guid.ToString("D", CultureInfo.InvariantCulture);
        return true;
    }
}
