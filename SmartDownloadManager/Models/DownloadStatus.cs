using System;
using System.Collections.Generic;
using System.Text;

namespace NovaDM.Models;

public enum DownloadStatus
{
    Queued = 0,
    Connecting = 1,
    Downloading = 2,
    Paused = 3,
    Stopped = 4,
    Merging = 5,
    Completed = 6,
    Error = 7,

    /// <summary>Waiting for its scheduled start time. Not an error, and not paused by the user.</summary>
    Scheduled = 8
}