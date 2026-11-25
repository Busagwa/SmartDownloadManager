using System.Text.Json;

namespace NovaDM.NativeHost.Cli;

/// <summary>
/// Console output for the management commands. In host mode nothing is ever written here:
/// stdout belongs exclusively to the native messaging frames.
/// </summary>
internal sealed class ConsoleReporter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly bool _json;
    private readonly bool _quiet;

    public ConsoleReporter(bool json, bool quiet)
    {
        _json = json;
        _quiet = quiet;
    }

    public bool IsJson => _json;

    /// <summary>A normal line. Suppressed in JSON mode and in quiet mode.</summary>
    public void Line(string message)
    {
        if (!_json && !_quiet) Console.Out.WriteLine(message);
    }

    /// <summary>An indented detail line. Suppressed in JSON mode and in quiet mode.</summary>
    public void Detail(string message)
    {
        if (!_json && !_quiet) Console.Out.WriteLine("    " + message);
    }

    /// <summary>A blank line between sections. Suppressed in JSON mode and in quiet mode.</summary>
    public void Blank()
    {
        if (!_json && !_quiet) Console.Out.WriteLine();
    }

    /// <summary>Errors always reach stderr unless explicitly silenced by quiet mode.</summary>
    public void Error(string message)
    {
        if (!_quiet) Console.Error.WriteLine(message);
    }

    /// <summary>Writes a JSON document to stdout. Only used in JSON mode.</summary>
    public void Json(object payload)
    {
        if (_json) Console.Out.WriteLine(JsonSerializer.Serialize(payload, JsonOptions));
    }
}
