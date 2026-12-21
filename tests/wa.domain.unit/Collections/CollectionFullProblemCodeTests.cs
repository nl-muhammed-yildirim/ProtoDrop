using wa.domain;
using wa.domain.Errors;

namespace wa.domain.unit.Collections;

/// <summary>D-37 (CHORE-collect-entry-cap): the COLLECTION_FULL problem code and the entry cap constant.</summary>
public class CollectionFullProblemCodeTests
{
    [Fact]
    public void CollectionFull_Is409_WithTitle()
    {
        Assert.Equal("COLLECTION_FULL", ProblemCodes.CollectionFull);
        Assert.Equal(409, ProblemCodes.StatusOf(ProblemCodes.CollectionFull));
        Assert.Equal("Collection full", ProblemCodes.TitleOf(ProblemCodes.CollectionFull));
    }

    [Fact]
    public void MaxEntries_IsD37Value() => Assert.Equal(200, Collection.MaxEntries);
}
