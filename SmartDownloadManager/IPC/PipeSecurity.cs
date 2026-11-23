using System.IO.Pipes;

namespace NovaDM.IPC;

public static class PipeSecurity
{
    public static PipeSecuritySettings CreateCurrentUserSettings()
    {
        return new PipeSecuritySettings();
    }
}

public sealed record PipeSecuritySettings
{
    public PipeTransmissionMode TransmissionMode => PipeTransmissionMode.Byte;
    public PipeOptions Options => PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;
}
