using Switchboard.Domain.Sessions;

namespace Switchboard.Application.Sessions;

/// <summary>What resuming a session needs: the agent that ran it and the folder it was started in.</summary>
public sealed record SessionLaunch(AgentKind Agent, string Directory);
