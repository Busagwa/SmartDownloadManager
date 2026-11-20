using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using System.Text;

namespace NovaDM.Helpers;

public static class FileNameHelper
{
    public static string Sanitize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "download";

        char[] invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (char c in name.Trim())
            sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);

        string result = sb.ToString().Trim().TrimEnd('.');
        if (result.Length > 180)
        {
            string ext = Path.GetExtension(result);
            if (ext.Length > 20) ext = "";
            string stem = Path.GetFileNameWithoutExtension(result);
            result = stem[..Math.Min(stem.Length, 180 - ext.Length)] + ext;
        }
        return result.Length == 0 ? "download" : result;
    }

    /// <summary>Returns "name.ext", or "name (1).ext", "name (2).ext"... until nothing collides.</summary>
    public static string GetUniqueName(string directory, string fileName, Func<string, bool> isTakenByOthers)
    {
        string stem = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        string candidate = fileName;
        for (int i = 1; i < 10_000; i++)
        {
            bool taken = File.Exists(Path.Combine(directory, candidate))
                         || Directory.Exists(Path.Combine(directory, candidate + ".novadm"))
                         || isTakenByOthers(candidate);
            if (!taken) return candidate;
            candidate = $"{stem} ({i}){ext}";
        }
        return $"{stem}_{Guid.NewGuid():N}{ext}";
    }
}