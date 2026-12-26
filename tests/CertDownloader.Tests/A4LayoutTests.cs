using CertDownloader.Providers.Microsoft;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

/// <summary>Layout math that fits and centers the certificate canvas on an A4 landscape page.</summary>
public class A4LayoutTests
{
    private const double W = MicrosoftProvider.A4PrintableWidthPx;
    private const double H = MicrosoftProvider.A4PrintableHeightPx;

    [Fact]
    public void WiderCanvas_IsLimitedByWidth_AndCenteredVertically()
    {
        var l = MicrosoftProvider.ComputeA4Layout(2 * W, H / 2);

        Assert.Equal(0.5, l.Scale, 3);
        Assert.Equal(0, l.OffsetLeftPx, 1);
        Assert.True(l.OffsetTopPx > 0);
    }

    [Fact]
    public void TallerCanvas_IsLimitedByHeight_AndCenteredHorizontally()
    {
        var l = MicrosoftProvider.ComputeA4Layout(W / 2, 2 * H);

        Assert.Equal(0.5, l.Scale, 3);
        Assert.Equal(0, l.OffsetTopPx, 1);
        Assert.True(l.OffsetLeftPx > 0);
    }

    [Fact]
    public void SmallerCanvas_IsScaledUp_AndCentered()
    {
        var l = MicrosoftProvider.ComputeA4Layout(W / 1.5, H / 1.5);

        Assert.Equal(1.5, l.Scale, 2);
    }

    [Fact]
    public void ExactPrintableSize_NeedsNoScaleOrOffset()
    {
        var l = MicrosoftProvider.ComputeA4Layout(W, H);

        Assert.Equal(1, l.Scale, 3);
        Assert.InRange(l.OffsetLeftPx, 0, 1);
        Assert.InRange(l.OffsetTopPx, 0, 1);
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(100, 0)]
    [InlineData(-1, 100)]
    public void NonPositiveSize_Throws(double w, double h) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => MicrosoftProvider.ComputeA4Layout(w, h));

    /// <summary>Within the scale limits, the scaled canvas plus centering offsets stays inside the printable area.</summary>
    [Property(MaxTest = 200)]
    public Property ScaledCanvasStaysWithinPrintableArea() =>
        Prop.ForAll(
            Arb.From(Gen.Choose(50, 5000)),
            Arb.From(Gen.Choose(50, 5000)),
            (w, h) =>
            {
                var l = MicrosoftProvider.ComputeA4Layout(w, h);
                const double eps = 1e-6;
                return l.OffsetLeftPx >= 0 && l.OffsetTopPx >= 0
                    && (w + 2 * l.OffsetLeftPx) * l.Scale <= W + eps
                    && (h + 2 * l.OffsetTopPx) * l.Scale <= H + eps;
            });
}
