using System.Globalization;
using NetPulse.Core.Models;

namespace NetPulse.Core.Utilities;

public static class SpeedFormatter
{
    public sealed record FormattedValue(string NumberText, string UnitText)
    {
        public string FullText => string.IsNullOrEmpty(UnitText) ? NumberText : $"{NumberText} {UnitText}";
    }

    public static FormattedValue FormatSpeed(double bytesPerSec, UnitSystem unitSystem, bool compactUnit = false)
    {
        if (bytesPerSec < 0 || double.IsNaN(bytesPerSec) || double.IsInfinity(bytesPerSec))
        {
            bytesPerSec = 0;
        }

        double step = unitSystem == UnitSystem.Binary ? 1024.0 : 1000.0;
        string[] units = compactUnit
            ? ["B", "K", "M", "G"]
            : ["B/s", "KB/s", "MB/s", "GB/s"];

        int unitIndex = 0;
        double value = bytesPerSec;

        while (value >= step && unitIndex < units.Length - 1)
        {
            value /= step;
            unitIndex++;
        }

        string numberText = unitIndex == 0
            ? value.ToString("0", CultureInfo.InvariantCulture)
            : value >= 100
                ? value.ToString("0.0", CultureInfo.InvariantCulture)
                : value.ToString("0.00", CultureInfo.InvariantCulture);

        return new FormattedValue(numberText, units[unitIndex]);
    }

    public static string FormatBytes(long bytes, UnitSystem unitSystem)
    {
        if (bytes < 0) bytes = 0;

        double step = unitSystem == UnitSystem.Binary ? 1024.0 : 1000.0;
        string[] units = ["B", "KB", "MB", "GB", "TB"];

        int unitIndex = 0;
        double value = bytes;
        while (value >= step && unitIndex < units.Length - 1)
        {
            value /= step;
            unitIndex++;
        }

        return unitIndex == 0
            ? $"{value.ToString("0", CultureInfo.InvariantCulture)} {units[unitIndex]}"
            : $"{value.ToString("0.00", CultureInfo.InvariantCulture)} {units[unitIndex]}";
    }
}
