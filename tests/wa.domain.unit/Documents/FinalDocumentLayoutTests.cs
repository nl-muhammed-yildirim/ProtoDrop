using System.Globalization;
using wa.domain;

namespace wa.domain.unit.Documents;

/// <summary>US-033-01 (EC-033-2): placement and stamp math of the final PDF.</summary>
public class FinalDocumentLayoutTests
{
    private const double A4W = 595;
    private const double A4H = 842;

    [Fact]
    public void Index0_IsBottomLeft_OnPageOne()
    {
        var p = FinalDocumentLayout.Place(1, 3, 0, A4W, A4H);

        Assert.Equal(0, p.PageIndex);
        Assert.Equal(36, p.X);
        Assert.Equal(A4H - 36 - 12 - 48, p.Y);
        Assert.Equal(144, p.Width);
        Assert.Equal(48, p.Height);
    }

    [Fact]
    public void PageTwoOfThree_GivesPageIndexOne()
        => Assert.Equal(1, FinalDocumentLayout.Place(2, 3, 0, A4W, A4H).PageIndex);

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(-1)]
    public void OutOfRangePage_FallsBackToFirst(int pageNumber)
        => Assert.Equal(0, FinalDocumentLayout.Place(pageNumber, 3, 0, A4W, A4H).PageIndex);

    [Fact]
    public void Index1_IsOffsetRightBy152()
    {
        var a = FinalDocumentLayout.Place(1, 1, 0, A4W, A4H);
        var b = FinalDocumentLayout.Place(1, 1, 1, A4W, A4H);

        Assert.Equal(152, b.X - a.X);
        Assert.Equal(a.Y, b.Y);
    }

    [Fact]
    public void FullRow_WrapsToNextRowUp()
    {
        var perRow = (int)Math.Floor((A4W - 72 + 8) / 152); // 3 on A4
        var first = FinalDocumentLayout.Place(1, 1, 0, A4W, A4H);
        var wrapped = FinalDocumentLayout.Place(1, 1, perRow, A4W, A4H);

        Assert.Equal(3, perRow);
        Assert.Equal(first.X, wrapped.X);
        Assert.Equal(48 + 12 + 8, first.Y - wrapped.Y);
    }

    [Fact]
    public void Stamp_SitsUnderTheImage_InTheSameColumn()
    {
        var p = FinalDocumentLayout.Place(1, 1, 1, A4W, A4H);

        Assert.Equal(p.X, p.StampX);
        Assert.Equal(p.Y + 48 + 12, p.StampY);
    }

    [Fact]
    public void FormatStamp_IsInvariantUtc_UnderTurkishCulture()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");

            Assert.Equal("2026-12-25 10:00 UTC", FinalDocumentLayout.FormatStamp(new DateTime(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc)));
            Assert.Equal("2026-12-25 10:00 UTC", FinalDocumentLayout.FormatStamp(new DateTime(2026, 12, 25, 10, 0, 0, DateTimeKind.Unspecified)));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
