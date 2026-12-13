using wa.application.UseCases.Collections;

namespace wa.application.unit.Privacy;

/// <summary>US-068-03 (AC-068-3.2, EC-068-3.1): the records behind the anonymous collection responses carry one PII value, the collector's public name, and no email.</summary>
public class PublicCollectionPiiTests
{
    [Theory]
    [InlineData(typeof(GetPublicCollectionResult))]
    [InlineData(typeof(FinalizeSubmissionResult))]
    [InlineData(typeof(SubmissionTarget))]
    public void PublicPathRecord_OnlyPiiStringIsCollectorName(Type record)
    {
        var pii = record.GetProperties()
            .Where(p => p.PropertyType == typeof(string) && PiiConvention.IsPiiLookingName(p.Name))
            .Select(p => p.Name);

        Assert.Equal(["CollectorName"], pii);
    }
}
