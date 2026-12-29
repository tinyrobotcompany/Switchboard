using System.Diagnostics;
using Switchboard.Application.Sessions;
using Switchboard.Domain.Sessions;

namespace Switchboard.Infrastructure.Tests.Logs;

/// <summary>Records what a follower delivers, with the time each event arrived.</summary>
internal sealed class RecordingSink : ISessionEventSink
{
    /// <summary>TT5: how long a wait for an event that does arrive may take; a slow machine only makes it slower.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly Lock gate = new();
    private readonly List<string> log = [];
    private readonly List<(SessionEvent Event, long ArrivedAt)> events = [];

    /// <summary>Everything delivered, in order: "event:&lt;session&gt;:&lt;raw&gt;" or "replace:&lt;session&gt;", or "replace:&lt;session&gt;:&lt;agent&gt;" for one sub-agent.</summary>
    public IReadOnlyList<string> Log
    {
        get
        {
            lock (gate)
            {
                return [.. log];
            }
        }
    }

    public IReadOnlyList<string> Raws
    {
        get
        {
            lock (gate)
            {
                return [.. events.Select(e => e.Event.Raw)];
            }
        }
    }

    public IReadOnlyList<SessionEvent> Events
    {
        get
        {
            lock (gate)
            {
                return [.. events.Select(e => e.Event)];
            }
        }
    }

    public void Receive(SessionEvent sessionEvent)
    {
        lock (gate)
        {
            events.Add((sessionEvent, Stopwatch.GetTimestamp()));
            log.Add($"event:{sessionEvent.SessionId}:{sessionEvent.Raw}");
        }
    }

    public void Replace(string sessionId)
    {
        lock (gate)
        {
            log.Add($"replace:{sessionId}");
        }
    }

    public void ReplaceAgent(string sessionId, string agentId)
    {
        lock (gate)
        {
            log.Add($"replace:{sessionId}:{agentId}");
        }
    }

    /// <summary>When the event with this raw line arrived (a <see cref="Stopwatch"/> timestamp).</summary>
    public long? ArrivalOf(string raw)
    {
        lock (gate)
        {
            return events.Where(e => e.Event.Raw == raw).Select(e => (long?)e.ArrivedAt).FirstOrDefault();
        }
    }

    public async Task WaitForRawAsync(string raw, TimeSpan? timeout = null)
    {
        var deadline = Stopwatch.StartNew();
        var limit = timeout ?? Patience;
        while (!Raws.Contains(raw))
        {
            if (deadline.Elapsed > limit)
            {
                Assert.Fail($"No event for '{raw}' within {limit}. Received: {string.Join(" | ", Log)}");
            }

            await Task.Delay(20);
        }
    }

    public async Task WaitForAsync(Func<IReadOnlyList<string>, bool> condition, TimeSpan? timeout = null)
    {
        var deadline = Stopwatch.StartNew();
        var limit = timeout ?? Patience;
        while (!condition(Log))
        {
            if (deadline.Elapsed > limit)
            {
                Assert.Fail($"Condition not met within {limit}. Received: {string.Join(" | ", Log)}");
            }

            await Task.Delay(20);
        }
    }
}
