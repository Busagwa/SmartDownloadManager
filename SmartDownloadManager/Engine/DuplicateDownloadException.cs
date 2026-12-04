namespace NovaDM.Engine;

/// <summary>
/// The same link is already in the list. Adding it again would download the file twice and, because the
/// unique-name helper runs, save a second copy called "file (1).ext".
/// </summary>
internal sealed class DuplicateDownloadException : Exception
{
    public DuplicateDownloadException(string existingName, string status, string directory)
        : base($"Already in the list: {existingName} ({status}) in {directory}.")
    {
        ExistingName = existingName;
        Status = status;
        Directory = directory;
    }

    public string ExistingName { get; }
    public string Status { get; }
    public string Directory { get; }
}