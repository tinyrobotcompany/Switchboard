using System.Reflection;
using Switchboard.Api.Factory;
using Switchboard.Domain.Factory;
using Switchboard.Infrastructure.Factory;

namespace Switchboard.Api.Tests.Factory;

/// <summary>
/// FB25, ADR-0016: the factory's code lives in <c>*.Factory</c> namespaces; only <see cref="GhCli"/> starts a process,
/// and no factory type opens a network connection itself. <c>PlanIsolationTests</c> keeps Plan code free of both.
/// </summary>
public sealed class FactoryIsolationTests
{
    private static readonly string[] Network = ["System.Net.Sockets.", "System.Net.Http.", "System.Net.WebSockets.", "System.Net.Dns", "System.Net.WebRequest", "System.Net.WebClient"];

    private static IEnumerable<Type> FactoryTypes() =>
        new[] { typeof(FactoryEndpoints), typeof(FactoryBoard), typeof(GhCli) }
            .Select(type => type.Assembly)
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.Namespace?.EndsWith(".Factory", StringComparison.Ordinal) == true);

    private static IEnumerable<(Type Owner, string Used)> Uses() =>
        from type in FactoryTypes()
        from method in IlScan.MethodsOf(type)
        from member in IlScan.MembersUsedBy(method)
        let used = (member as Type ?? member.DeclaringType)?.FullName ?? ""
        select (Outermost(type), used);

    private static Type Outermost(Type type) => type.DeclaringType is { } outer ? Outermost(outer) : type;

    [Fact]
    public void Only_GhCli_starts_a_process() // FB25
    {
        var starters = Uses().Where(use => use.Used.StartsWith("System.Diagnostics.Process", StringComparison.Ordinal))
            .Select(use => use.Owner).Distinct().ToList();

        Assert.Equal([typeof(GhCli)], starters);
    }

    /// <summary>Every method reached from <paramref name="roots"/>, following calls into Switchboard code.</summary>
    private static HashSet<MethodBase> Reached(IEnumerable<MethodBase> roots)
    {
        var seen = new HashSet<MethodBase>();
        var queue = new Queue<MethodBase>(roots);
        while (queue.TryDequeue(out var method))
        {
            if (!seen.Add(method)) continue;
            foreach (var member in IlScan.MembersUsedBy(method))
            {
                var owner = member as Type ?? member.DeclaringType;
                if (owner?.Assembly.GetName().Name?.StartsWith("Switchboard.", StringComparison.Ordinal) != true) continue;
                if (member is MethodBase called) queue.Enqueue(called);
                // An async method or lambda lives in a compiler-made type (its state machine or closure): follow all of it.
                if (owner.Name.Contains('<', StringComparison.Ordinal))
                {
                    foreach (var sibling in IlScan.MethodsOf(owner)) queue.Enqueue(sibling);
                }
            }
        }

        return seen;
    }

    private static MethodBase Handler(string name) =>
        typeof(FactoryEndpoints).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static)
        ?? throw new InvalidOperationException($"FactoryEndpoints has no {name}");

    [Fact]
    public void Only_the_board_handler_reaches_gh_and_the_repository_list_never_does() // FB25 FB26
    {
        var readBoard = typeof(GhCli).GetMethod(nameof(GhCli.ReadBoardAsync))!;
        var callers = new[] { typeof(FactoryEndpoints), typeof(FactoryBoard), typeof(GhCli) }
            .Select(type => type.Assembly).Append(typeof(Program).Assembly).Distinct()
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => IlScan.MethodsOf(type).Any(method => IlScan.MembersUsedBy(method).Contains(readBoard)))
            .Select(Outermost).Distinct().ToList();

        Assert.Equal([typeof(FactoryEndpoints)], callers);
        Assert.Contains(readBoard, Reached([Handler("ReadBoardAsync")]));
        Assert.Contains(readBoard, Reached([Handler("StartRunAsync")])); // FR3: the issue is read again before a start
        Assert.DoesNotContain(readBoard, Reached([Handler("ListRepositories")]));
    }

    [Fact]
    public void Only_the_run_handler_starts_a_terminal() // FR10 FR1
    {
        var start = typeof(Switchboard.Application.Terminals.ITerminalHost).GetMethod(nameof(Switchboard.Application.Terminals.ITerminalHost.StartAsync))!;
        var starters = FactoryTypes()
            .Where(type => IlScan.MethodsOf(type).Any(method => IlScan.MembersUsedBy(method).Contains(start)))
            .Select(Outermost).Distinct().ToList();

        Assert.Equal([typeof(FactoryEndpoints)], starters);
        Assert.Contains(start, Reached([Handler("StartRunAsync")]));
        Assert.DoesNotContain(start, Reached([Handler("ReadBoardAsync")]));
        Assert.DoesNotContain(start, Reached([Handler("ListRepositories")]));
    }

    [Fact]
    public void No_factory_type_opens_a_network_connection() // FB25
    {
        Assert.DoesNotContain(Uses(), use => Network.Any(prefix => use.Used.StartsWith(prefix, StringComparison.Ordinal)));
    }

    [Fact]
    public void The_factory_spans_its_layers() // FB25
    {
        Assert.Equal(
            ["Switchboard.Api", "Switchboard.Domain", "Switchboard.Infrastructure"],
            FactoryTypes().Select(type => type.Assembly.GetName().Name).Distinct().Order(StringComparer.Ordinal));
    }

    /// <summary>The token behind gh can write, so every command must stay a plain read of one named repository (FB30).</summary>
    [Fact]
    public void Every_gh_command_is_a_list_read_of_one_named_repository() // FB30
    {
        string[] writeOrRawFlags = ["-X", "--method", "--input", "-f", "-F", "--field", "--raw-field", "--web", "--hostname"];
        Assert.NotEmpty(GhCli.Commands);
        Assert.All(GhCli.Commands, command =>
        {
            Assert.Contains(command[0], (string[])["issue", "pr"]);
            Assert.Equal("list", command[1]);
            Assert.DoesNotContain("api", command);
            Assert.Empty(command.Intersect(writeOrRawFlags));
            var repo = command.ToList().IndexOf("--repo");
            Assert.True(repo > 0 && command[repo + 1] == "{repo}", string.Join(' ', command));
            Assert.Single(command, argument => argument == "{repo}");
        });
    }

    [Fact]
    public void GhCli_runs_only_the_two_board_commands() // FB20
    {
        Assert.Equal(
            [
                "issue list --repo {repo} --state open --limit 200 --json number,title,labels,body,url",
                "pr list --repo {repo} --state open --limit 200 --json number,isDraft,closingIssuesReferences,url",
            ],
            GhCli.Commands.Select(command => string.Join(' ', command)));
        Assert.DoesNotContain(typeof(GhCli).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly),
            method => method.GetParameters().Any(parameter => parameter.ParameterType == typeof(string[]) || parameter.ParameterType == typeof(IEnumerable<string>)));
    }
}
