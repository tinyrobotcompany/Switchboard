using System.Text;

namespace Switchboard.Infrastructure.Tests.Logs;

/// <summary>A temporary pair of Claude and Codex log roots, deleted at the end of the test.</summary>
internal sealed class LogTree : IDisposable
{
    public static readonly DateTime LongAgo = DateTime.UtcNow.AddDays(-3);

    private readonly string root = Path.Combine(Path.GetTempPath(), $"session-log-follower-{Guid.NewGuid():N}");

    public LogTree()
    {
        Directory.CreateDirectory(ClaudeRoot);
        Directory.CreateDirectory(CodexRoot);
    }

    public string ClaudeRoot => Path.Combine(root, "claude", "projects");
    public string CodexRoot => Path.Combine(root, "codex", "sessions");

    public string ClaudeFile(string sessionId, string project = "-Users-example-demo") =>
        Path.Combine(ClaudeRoot, project, $"{sessionId}.jsonl");

    public string ClaudeSubAgentFile(string sessionId, string agentId, string project = "-Users-example-demo") =>
        Path.Combine(ClaudeRoot, project, sessionId, "subagents", $"agent-{agentId}.jsonl");

    public string CodexFile(string uuid, string day = "2026/12/03", string time = "2026-12-03T10-00-00") =>
        Path.Combine(CodexRoot, day, $"rollout-{time}-{uuid}.jsonl");

    public static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    public static void Append(string path, string text) => AppendBytes(path, Encoding.UTF8.GetBytes(text));

    public static void AppendBytes(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        stream.Write(bytes);
    }

    public static void MakeOld(string path) => File.SetLastWriteTimeUtc(path, LongAgo);

    public void Dispose()
    {
        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A watcher may still hold the folder for a moment; the scratch folder is cleaned later.
        }
    }
}
