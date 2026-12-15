using System.Text.Json;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Gui.Cases;

/// <summary>
/// One Case per recorded Oracle page: Yoga's gentest fixture of that name (v3.2.2, MIT, see <c>tests/recordings/gui-layout/YOGA-LICENSE</c>)
/// run in headless Chromium for both the ltr and the rtl container. Regenerate the pages and recordings as <c>eng/oracles/README.md</c> says.
/// </summary>
public static class DifferentialCases
{
    private static readonly string[] Fixtures =
    [
        "YGAbsolutePositionTest", "YGAlignContentTest", "YGAlignItemsTest", "YGAlignSelfTest", "YGAndroidNewsFeed", "YGAspectRatioTest",
        "YGAutoTest", "YGBorderTest", "YGBoxSizingTest", "YGDimensionTest", "YGDisplayTest", "YGFlexDirectionTest", "YGFlexTest",
        "YGFlexWrapTest", "YGGapTest", "YGIntrinsicSizeTest", "YGJustifyContentTest", "YGMarginTest", "YGMinMaxDimensionTest",
        "YGPaddingTest", "YGPercentageTest", "YGRoundingTest", "YGSizeOverflowTest", "YGStaticPositionTest",
    ];

    [Case]
    public static void Absolute_position() => Differential.Run("YGAbsolutePositionTest");

    [Case]
    public static void Align_content() => Differential.Run("YGAlignContentTest");

    [Case]
    public static void Align_items() => Differential.Run("YGAlignItemsTest");

    [Case]
    public static void Align_self() => Differential.Run("YGAlignSelfTest");

    [Case]
    public static void Android_news_feed() => Differential.Run("YGAndroidNewsFeed");

    [Case]
    public static void Aspect_ratio() => Differential.Run("YGAspectRatioTest");

    [Case]
    public static void Auto() => Differential.Run("YGAutoTest");

    [Case]
    public static void Border() => Differential.Run("YGBorderTest");

    [Case]
    public static void Box_sizing() => Differential.Run("YGBoxSizingTest");

    [Case]
    public static void Dimension() => Differential.Run("YGDimensionTest");

    [Case]
    public static void Display() => Differential.Run("YGDisplayTest");

    [Case]
    public static void Flex_direction() => Differential.Run("YGFlexDirectionTest");

    [Case]
    public static void Flex() => Differential.Run("YGFlexTest");

    [Case]
    public static void Flex_wrap() => Differential.Run("YGFlexWrapTest");

    [Case]
    public static void Gap() => Differential.Run("YGGapTest");

    [Case]
    public static void Intrinsic_size() => Differential.Run("YGIntrinsicSizeTest");

    [Case]
    public static void Justify_content() => Differential.Run("YGJustifyContentTest");

    [Case]
    public static void Margin() => Differential.Run("YGMarginTest");

    [Case]
    public static void Min_max_dimension() => Differential.Run("YGMinMaxDimensionTest");

    [Case]
    public static void Padding() => Differential.Run("YGPaddingTest");

    [Case]
    public static void Percentage() => Differential.Run("YGPercentageTest");

    [Case]
    public static void Rounding() => Differential.Run("YGRoundingTest");

    [Case]
    public static void Size_overflow() => Differential.Run("YGSizeOverflowTest");

    [Case]
    public static void Static_position() => Differential.Run("YGStaticPositionTest");

    [Case]
    public static void Text_roots_skipped_match_the_deviation_list()
    {
        using var doc = JsonDocument.Parse(OracleRecordings.ReadText("deviations.json"));
        Assert.Equal(doc.RootElement.GetProperty("textSkippedRoots").GetInt32(), Differential.CountTextSkipped(Fixtures));
    }
}
