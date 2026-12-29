using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace wa.domain;

/// <summary>
/// US-043-02 (FR-043-1, TA-3.4): the parsed, validated form of <see cref="Workspace.LimitsOverrides"/> — a partial <see cref="LimitsRecord"/> with a closed key set.
/// Present keys replace the plan's value (looser or stricter, EC-043-1); absent keys inherit.
/// </summary>
public sealed class WorkspaceLimitsOverrides
{
    private const string MaxTransferSizeKey = "maxTransferSize";
    private const string MaxZipSizeKey = "maxZipSize";
    private const string RetentionDaysKey = "retentionDays";
    private const string StorageQuotaKey = "storageQuota";
    private const string ActiveTransfersMaxKey = "activeTransfersMax";

    /// <summary>The closed set of override keys, spelled as the <see cref="LimitsRecord"/> wire names.</summary>
    public static IReadOnlyList<string> Keys { get; } = [MaxTransferSizeKey, MaxZipSizeKey, RetentionDaysKey, StorageQuotaKey, ActiveTransfersMaxKey];

    /// <summary>The empty override set: every limit is inherited.</summary>
    public static WorkspaceLimitsOverrides None { get; } = new();

    /// <summary>Override of MAX_TRANSFER_SIZE in bytes, or null to inherit.</summary>
    public long? MaxTransferSize { get; private init; }

    /// <summary>Override of MAX_ZIP_SIZE in bytes, or null to inherit.</summary>
    public long? MaxZipSize { get; private init; }

    /// <summary>Override of RETENTION_DAYS, or null to inherit.</summary>
    public int? RetentionDays { get; private init; }

    /// <summary>Override of STORAGE_QUOTA in bytes, or null to inherit.</summary>
    public long? StorageQuota { get; private init; }

    /// <summary>Override of ACTIVE_TRANSFERS_MAX (-1 = unlimited), or null to inherit.</summary>
    public int? ActiveTransfersMax { get; private init; }

    /// <summary>EC-043-5: true when any present override is 0 — new sends from the workspace are turned off.</summary>
    public bool DisablesSends =>
        MaxTransferSize == 0 || MaxZipSize == 0 || RetentionDays == 0 || StorageQuota == 0 || ActiveTransfersMax == 0;

    /// <summary>Number of keys that carry an override.</summary>
    public int Count =>
        (MaxTransferSize.HasValue ? 1 : 0) + (MaxZipSize.HasValue ? 1 : 0) + (RetentionDays.HasValue ? 1 : 0)
        + (StorageQuota.HasValue ? 1 : 0) + (ActiveTransfersMax.HasValue ? 1 : 0);

    /// <summary>The present override values by wire key, in <see cref="Keys"/> order, widened to <see cref="long"/>.</summary>
    /// <returns>A dictionary with present keys only; empty when nothing is overridden.</returns>
    public IReadOnlyDictionary<string, long> ToValues()
    {
        var values = new Dictionary<string, long>(StringComparer.Ordinal);
        if (MaxTransferSize is { } mts) values[MaxTransferSizeKey] = mts;
        if (MaxZipSize is { } mzs) values[MaxZipSizeKey] = mzs;
        if (RetentionDays is { } rd) values[RetentionDaysKey] = rd;
        if (StorageQuota is { } sq) values[StorageQuotaKey] = sq;
        if (ActiveTransfersMax is { } atm) values[ActiveTransfersMaxKey] = atm;
        return values;
    }

    /// <summary>The canonical stored JSON: present keys only, in <see cref="Keys"/> order. Always round-trips through <see cref="TryParse"/>.</summary>
    /// <returns>The JSON object, or null when no key carries an override.</returns>
    public string? ToJson() => Count == 0 ? null : JsonSerializer.Serialize(ToValues());

    /// <summary>
    /// Parses the stored JSON. Null or blank means no overrides. Error text names the key, never a value.
    /// </summary>
    /// <param name="json">The stored JSON object, or null.</param>
    /// <param name="overrides">The parsed overrides when the call succeeds.</param>
    /// <param name="error">Why the JSON was rejected when the call fails.</param>
    /// <returns><see langword="true"/> when the JSON is valid.</returns>
    public static bool TryParse(string? json, [NotNullWhen(true)] out WorkspaceLimitsOverrides? overrides, [NotNullWhen(false)] out string? error)
    {
        overrides = null;
        error = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            overrides = None;
            return true;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = "Limit overrides must be a JSON object.";
                return false;
            }

            long? maxTransferSize = null, maxZipSize = null, storageQuota = null;
            int? retentionDays = null, activeTransfersMax = null;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                var name = prop.Name;
                if (!Keys.Contains(name, StringComparer.Ordinal))
                {
                    error = $"Unknown limit override key '{name}'.";
                    return false;
                }

                if (!seen.Add(name))
                {
                    error = $"Limit override key '{name}' appears more than once.";
                    return false;
                }

                if (prop.Value.ValueKind != JsonValueKind.Number || !prop.Value.TryGetInt64(out var value))
                {
                    error = $"Limit override '{name}' must be an integer.";
                    return false;
                }

                bool intKey = name is RetentionDaysKey or ActiveTransfersMaxKey;
                long min = name == ActiveTransfersMaxKey ? -1 : 0;
                long max = intKey ? int.MaxValue : long.MaxValue;
                if (value < min || value > max)
                {
                    error = $"Limit override '{name}' is out of range.";
                    return false;
                }

                switch (name)
                {
                    case MaxTransferSizeKey: maxTransferSize = value; break;
                    case MaxZipSizeKey: maxZipSize = value; break;
                    case RetentionDaysKey: retentionDays = (int)value; break;
                    case StorageQuotaKey: storageQuota = value; break;
                    default: activeTransfersMax = (int)value; break;
                }
            }

            overrides = new WorkspaceLimitsOverrides
            {
                MaxTransferSize = maxTransferSize,
                MaxZipSize = maxZipSize,
                RetentionDays = retentionDays,
                StorageQuota = storageQuota,
                ActiveTransfersMax = activeTransfersMax
            };
            return true;
        }
        catch (JsonException)
        {
            error = "Limit overrides are not valid JSON.";
            return false;
        }
    }

    /// <summary>
    /// Returns a new <see cref="LimitsRecord"/>: every property copied from <paramref name="plan"/>, the present override keys replaced.
    /// MAX_SINGLE_FILE follows a transfer-size override (Part 2: it equals MAX_TRANSFER_SIZE for every plan).
    /// </summary>
    /// <param name="plan">The plan limits the workspace inherits.</param>
    /// <returns>The effective limits of the workspace.</returns>
    public LimitsRecord ApplyTo(LimitsRecord plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return new LimitsRecord
        {
            MaxTransferSize = MaxTransferSize ?? plan.MaxTransferSize,
            MaxSingleFile = MaxTransferSize ?? plan.MaxSingleFile,
            MaxZipSize = MaxZipSize ?? plan.MaxZipSize,
            RetentionDays = RetentionDays ?? plan.RetentionDays,
            GraceDays = plan.GraceDays,
            MaxDownloads = plan.MaxDownloads,
            MaxEmails = plan.MaxEmails,
            StorageQuota = StorageQuota ?? plan.StorageQuota,
            ActiveTransfersMax = ActiveTransfersMax ?? plan.ActiveTransfersMax,
            MaxLogoSize = plan.MaxLogoSize
        };
    }
}
