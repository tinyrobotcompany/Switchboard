namespace Switchboard.Api.Security;

/// <summary>The <c>Switchboard</c> configuration section: where the local server listens and keeps its state (ADR-0004).</summary>
public sealed class LocalServerOptions
{
    public const string Section = "Switchboard";

    /// <summary>The TCP port on 127.0.0.1. Default 4820 (Simon, 2026-12-02).</summary>
    public int Port { get; set; } = 4820;

    /// <summary>Holds the start-up token file. Tests point it at a temporary directory.</summary>
    public string StateDirectory { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".switchboard");

    /// <summary>Agents start only in folders inside this one (SWB-062, #45). Tests point it at a temporary directory.</summary>
    public string HomeDirectory { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>The exported UI to serve (<c>frontend/out</c>), or null to serve none. Set by <c>scripts/switchboard.sh</c>.</summary>
    public string? UiRoot { get; set; }

    /// <summary>The installed release (from the package's VERSION file, set by the start command), or null when run from
    /// source. Only an installed Switchboard checks for updates.</summary>
    public string? Version { get; set; }

    /// <summary>Whether an installed Switchboard asks GitHub, once a day, for a newer release (ADR-0004 rule 8).
    /// <c>Switchboard__UpdateCheck=false</c> turns it off.</summary>
    public bool UpdateCheck { get; set; } = true;

    /// <summary>How this copy was installed, as the start command found it: "apt" for the Debian package (ADR-0009), whose
    /// update notice then gives the apt command; null otherwise.</summary>
    public string? Installer { get; set; }

    public bool HasValidPort => Port is >= 1 and <= 65535;
}
