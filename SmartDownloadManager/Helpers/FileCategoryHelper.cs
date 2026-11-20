using System.IO;
using System;
using System.Collections.Generic;
using System.Text;

namespace NovaDM.Helpers;

public enum FileCategory { Other, Video, Music, Documents, Compressed, Programs }

public static class FileCategoryHelper
{
    private static readonly Dictionary<string, FileCategory> Map = Build();

    private static Dictionary<string, FileCategory> Build()
    {
        var map = new Dictionary<string, FileCategory>(StringComparer.OrdinalIgnoreCase);
        void Add(FileCategory category, string extensions)
        {
            foreach (var ext in extensions.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                map["." + ext] = category;
        }
        Add(FileCategory.Video, "mp4 mkv avi mov wmv flv webm m4v mpg mpeg 3gp ts m3u8 mpd");
        Add(FileCategory.Music, "mp3 flac wav aac ogg m4a wma opus");
        Add(FileCategory.Documents, "pdf doc docx xls xlsx ppt pptx txt rtf odt csv epub");
        Add(FileCategory.Compressed, "zip rar 7z tar gz bz2 xz iso");
        Add(FileCategory.Programs, "exe msi msix appx apk dmg bat cmd");
        return map;
    }

    public static FileCategory FromFileName(string fileName) =>
        Map.TryGetValue(Path.GetExtension(fileName), out var category) ? category : FileCategory.Other;
}