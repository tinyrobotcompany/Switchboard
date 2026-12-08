using Switchboard.Domain.Sessions;

namespace Switchboard.Application.Sessions;

/// <summary>What resuming a session needs: the agent that ran it and the folder it was started in.</summary>
public sealed record SessionLaunch(AgentKind Agent, string Directory);

/// <summary>A started session as the catalog knows it: its agent, the folder it was started in, and when.</summary>
public sealed record KnownLaunch(string SessionId, AgentKind Agent, string Directory, DateTimeOffset? StartedAt);
