using System;
using System.Collections.Generic;
using System.Text;

namespace NovaDM.Helpers;

public static class ByteFormat
{
    private static readonly string[] Units = { "B", "KB", "MB", "GB", "TB" };

    public static string Size(long bytes)
    {
        if (bytes < 0) return "Unknown";
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < Units.Length - 1) { value /= 1024; unit++; }
        return unit == 0 ? $"{bytes} B" : $"{value:0.##} {Units[unit]}";
    }

    public static string Speed(long bytesPerSecond) =>
        bytesPerSecond <= 0 ? "" : Size(bytesPerSecond) + "/s";

    public static string Duration(TimeSpan? time)
    {
        if (time is null) return "";
        var t = time.Value;
        if (t.TotalDays >= 1) return $"{(int)t.TotalDays}d {t.Hours}h";
        if (t.TotalHours >= 1) return $"{t.Hours}h {t.Minutes}m";
        if (t.TotalMinutes >= 1) return $"{t.Minutes}m {t.Seconds}s";
        return $"{t.Seconds}s";
    }
}