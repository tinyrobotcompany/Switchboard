using Switchboard.Domain.Sessions;

namespace Switchboard.Application.Sessions;

/// <summary>What <see cref="SessionCatalog.ChangesSince"/> returns: the catalog's current version and the sessions changed.</summary>
public sealed record CatalogChanges(long Version, IReadOnlyList<SessionChange> Sessions);

/// <summary>A session in its latest state, with the version of its last change.</summary>
public sealed record SessionChange(long Version, SessionSnapshot Session);
