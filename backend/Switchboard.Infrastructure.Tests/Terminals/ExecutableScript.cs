using System.Diagnostics;

namespace Switchboard.Infrastructure.Tests.Terminals;

/// <summary>
/// Writes a stand-in executable so that no test process ever holds it open for writing. A process another test starts
/// at that moment would inherit the open handle until it executes, and running the script then fails with "Text file
/// busy" on Linux (CI run of #152). The script is written to a side file, then copied into place by a child process.
/// </summary>
internal static class ExecutableScript
{
    public static void Write(string path, string text)
    {
        var source = path + ".text";
        File.WriteAllText(source, text);
        var info = new ProcessStartInfo("/bin/sh") { RedirectStandardError = true };
        foreach (var argument in new[] { "-c", "cp \"$1\" \"$2\" && chmod u+x \"$2\"", "sh", source, path })
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info)!;
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new IOException($"Could not write {path}: {error}");
        }
    }
}
