namespace NovaDM.IPC;

public static class PipeNames
{
    public const string MutexName = "Local\\NovaDM.Instance";
    public const string PipeName = "NovaDM.Ipc";
    public const int ProtocolVersion = 1;
    public const int MaximumMessageBytes = 1 * 1024 * 1024;
    public const int MaximumUrlLength = 8192;
}
