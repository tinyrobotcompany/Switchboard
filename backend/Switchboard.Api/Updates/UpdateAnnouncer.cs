using Microsoft.Extensions.Options;
using Switchboard.Api.Security;
using Switchboard.Application.Updates;

namespace Switchboard.Api.Updates;

/// <summary>Where the start-up notice is written: the terminal that ran <c>switchboard</c>, or a test's writer.</summary>
public sealed record UpdateTerminal(TextWriter Writer);

/// <summary>
/// The line the terminal that runs <c>switchboard</c> shows when a newer release exists (Simon, 2026-12-09), so it is
/// seen even before the page opens. Running switchboard installs it (packaging/switchboard): there is no command to type.
/// </summary>
public static class UpdateAnnouncement
{
    /// <summary>What an apt install runs to upgrade (ADR-0009, "Tell, don't run"): Simon runs it; Switchboard never runs sudo.</summary>
    public const string AptCommand = "sudo apt update && sudo apt upgrade switchboard";

    /// <summary>The command that installs a newer release for this installer, or null when running switchboard does it.</summary>
    public static string? InstallCommand(string? installer) => installer == "apt" ? AptCommand : null;

    public static string? For(UpdateStatus status, string? installer = null) => !status.Available ? null
        : InstallCommand(installer) is { } command
            ? $"Switchboard {status.Latest} is available (you have {status.Current}): install it with {command}, then stop Switchboard with Ctrl+C and run switchboard again."
            : $"Switchboard {status.Latest} is available (you have {status.Current}): stop Switchboard with Ctrl+C and run switchboard to install it.";
}

/// <summary>
/// Asks for the latest release as Switchboard starts, so each run of <c>switchboard</c> learns of a new release, and
/// writes one line to its terminal when one exists (Simon, 2026-12-09). The page then gets the same answer. A notice is
/// never worth stopping Switchboard for: a failure here is logged and dropped, as an unhandled one would stop the whole
/// host.
/// </summary>
internal sealed partial class UpdateAnnouncer(
    UpdateChecker checker, UpdateTerminal terminal, IOptions<LocalServerOptions> options, ILogger<UpdateAnnouncer> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            if (UpdateAnnouncement.For(await checker.StatusAsync(stoppingToken), options.Value.Installer) is { } line)
            {
                await terminal.Writer.WriteLineAsync(line);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // The page still shows the notice. The whole error is logged: this path never holds the token or transcript
            // content (ADR-0004), unlike the session logs, whose failures are logged by type only.
            NoticeFailed(logger, e, e.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The start-up update notice failed with an unexpected {ExceptionType}.")]
    private static partial void NoticeFailed(ILogger logger, Exception exception, string exceptionType);
}
