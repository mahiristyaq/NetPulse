using System.Globalization;
using NetPulse.Core.Models;
using NetPulse.Core.Utilities;

namespace NetPulse.Tests;

public sealed class SpeedFormatterTests
{
    [Fact]
    public void FormatSpeed_Binary_BytesPerSecond()
    {
        var result = SpeedFormatter.FormatSpeed(512, UnitSystem.Binary);

        Assert.Equal("512", result.NumberText);
        Assert.Equal("B/s", result.UnitText);
        Assert.Equal("512 B/s", result.FullText);
    }

    [Fact]
    public void FormatSpeed_Binary_KilobytesPerSecond()
    {
        var result = SpeedFormatter.FormatSpeed(1024, UnitSystem.Binary);

        Assert.Equal("1.00", result.NumberText);
        Assert.Equal("KB/s", result.UnitText);
        Assert.Equal("1.00 KB/s", result.FullText);
    }

    [Fact]
    public void FormatSpeed_Decimal_KilobytesPerSecond()
    {
        var result = SpeedFormatter.FormatSpeed(1000, UnitSystem.Decimal);

        Assert.Equal("1.00", result.NumberText);
        Assert.Equal("KB/s", result.UnitText);
        Assert.Equal("1.00 KB/s", result.FullText);
    }

    [Fact]
    public void FormatSpeed_BinaryVsDecimal_BoundaryDifference()
    {
        // 1010 B/s is still B/s in Binary (< 1024) but KB/s in Decimal (>= 1000)
        var binary = SpeedFormatter.FormatSpeed(1010, UnitSystem.Binary);
        var @decimal = SpeedFormatter.FormatSpeed(1010, UnitSystem.Decimal);

        Assert.Equal("1010", binary.NumberText);
        Assert.Equal("B/s", binary.UnitText);

        Assert.Equal("1.01", @decimal.NumberText);
        Assert.Equal("KB/s", @decimal.UnitText);
    }

    [Fact]
    public void FormatSpeed_MegabytesAndGigabytesPerSecond()
    {
        var mb = SpeedFormatter.FormatSpeed(2.5 * 1024 * 1024, UnitSystem.Binary);
        Assert.Equal("2.50", mb.NumberText);
        Assert.Equal("MB/s", mb.UnitText);

        var gb = SpeedFormatter.FormatSpeed(1.25 * 1024 * 1024 * 1024, UnitSystem.Binary);
        Assert.Equal("1.25", gb.NumberText);
        Assert.Equal("GB/s", gb.UnitText);

        var decimalGb = SpeedFormatter.FormatSpeed(1_500_000_000, UnitSystem.Decimal);
        Assert.Equal("1.50", decimalGb.NumberText);
        Assert.Equal("GB/s", decimalGb.UnitText);
    }

    [Fact]
    public void FormatSpeed_HundredPlus_UsesSingleDecimalPlace()
    {
        var result = SpeedFormatter.FormatSpeed(150.5 * 1024, UnitSystem.Binary);

        Assert.Equal("150.5", result.NumberText);
        Assert.Equal("KB/s", result.UnitText);
    }

    [Theory]
    [InlineData(0, "0", "B")]
    [InlineData(1024, "1.00", "K")]
    [InlineData(2 * 1024 * 1024, "2.00", "M")]
    [InlineData(3L * 1024 * 1024 * 1024, "3.00", "G")]
    public void FormatSpeed_CompactUnits_ReturnsShortUnitBadges(double bytesPerSec, string expectedNum, string expectedUnit)
    {
        var result = SpeedFormatter.FormatSpeed(bytesPerSec, UnitSystem.Binary, compactUnit: true);

        Assert.Equal(expectedNum, result.NumberText);
        Assert.Equal(expectedUnit, result.UnitText);
        Assert.Equal($"{expectedNum} {expectedUnit}", result.FullText);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-12345.67)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void FormatSpeed_NegativeOrNonFinite_ClampsToZero(double input)
    {
        var result = SpeedFormatter.FormatSpeed(input, UnitSystem.Binary);

        Assert.Equal("0", result.NumberText);
        Assert.Equal("B/s", result.UnitText);
    }

    [Fact]
    public void FormatBytes_BinaryAndDecimal_FormatsAllUnits()
    {
        Assert.Equal("0 B", SpeedFormatter.FormatBytes(0, UnitSystem.Binary));
        Assert.Equal("500 B", SpeedFormatter.FormatBytes(500, UnitSystem.Binary));
        Assert.Equal("1.00 KB", SpeedFormatter.FormatBytes(1024, UnitSystem.Binary));
        Assert.Equal("1.00 MB", SpeedFormatter.FormatBytes(1024L * 1024, UnitSystem.Binary));
        Assert.Equal("1.00 GB", SpeedFormatter.FormatBytes(1024L * 1024 * 1024, UnitSystem.Binary));
        Assert.Equal("1.00 TB", SpeedFormatter.FormatBytes(1024L * 1024 * 1024 * 1024, UnitSystem.Binary));

        Assert.Equal("1.50 KB", SpeedFormatter.FormatBytes(1500, UnitSystem.Decimal));
        Assert.Equal("2.50 MB", SpeedFormatter.FormatBytes(2_500_000, UnitSystem.Decimal));
        Assert.Equal("1.00 TB", SpeedFormatter.FormatBytes(1_000_000_000_000L, UnitSystem.Decimal));
    }

    [Fact]
    public void FormatBytes_Negative_ClampsToZero()
    {
        Assert.Equal("0 B", SpeedFormatter.FormatBytes(-1024, UnitSystem.Binary));
    }
}
