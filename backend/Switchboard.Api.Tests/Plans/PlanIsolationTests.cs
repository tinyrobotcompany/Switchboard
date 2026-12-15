using System.Diagnostics;
using System.Net.Sockets;
using System.Reflection;
using System.Reflection.Emit;
using Switchboard.Api.Plans;
using Switchboard.Application.Plans;
using Switchboard.Domain.Plans;
using Switchboard.Infrastructure.Plans;

namespace Switchboard.Api.Tests.Plans;

/// <summary>
/// ADR-0010, PSEC-02: no Plan code path starts a process or opens a network connection. Every method of every type in
/// a <c>*.Plans</c> namespace is followed, through the IL of every Switchboard method it calls, to the framework
/// members it uses; none may be a process or network API.
/// </summary>
public sealed class PlanIsolationTests
{
    private static readonly string[] ForbiddenTypePrefixes =
    [
        "System.Diagnostics.Process",
        "System.Net.Sockets.",
        "System.Net.Http.",
        "System.Net.WebSockets.",
        "System.Net.NetworkInformation.",
        "System.Net.Dns",
        "System.Net.WebRequest",
        "System.Net.HttpWebRequest",
        "System.Net.WebClient",
        "System.Net.Security.",
    ];

    [Fact]
    public void No_plan_code_path_starts_a_process_or_opens_a_network_connection()
    {
        var plans = PlanTypes().ToList();
        Assert.Equal(
            ["Switchboard.Api", "Switchboard.Application", "Switchboard.Domain", "Switchboard.Infrastructure"],
            plans.Select(type => type.Assembly.GetName().Name).Distinct().Order(StringComparer.Ordinal));

        var violations = ForbiddenUses(plans.SelectMany(MethodsOf));

        Assert.Empty(violations);
    }

    [Fact]
    public void The_guard_finds_a_process_started_through_a_helper_and_a_socket_in_a_lambda()
    {
        var violations = ForbiddenUses(MethodsOf(typeof(StartsAProcess)));

        Assert.Contains(violations, v => v.Contains("System.Diagnostics.Process", StringComparison.Ordinal));
        Assert.Contains(violations, v => v.Contains("System.Net.Sockets.TcpClient", StringComparison.Ordinal));
    }

    private static IEnumerable<Type> PlanTypes() =>
        new[] { typeof(PlanEndpoints), typeof(PlanCatalog), typeof(PlanId), typeof(PlanWatcher) }
            .Select(type => type.Assembly)
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.Namespace?.EndsWith(".Plans", StringComparison.Ordinal) == true);

    private static IEnumerable<MethodBase> MethodsOf(Type type)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var nested in type.GetNestedTypes(all).SelectMany(MethodsOf))
        {
            yield return nested;
        }

        foreach (var method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
        {
            yield return method;
        }
    }

    /// <summary>Every forbidden member reached from <paramref name="roots"/>, following calls into Switchboard code.</summary>
    private static List<string> ForbiddenUses(IEnumerable<MethodBase> roots)
    {
        var violations = new List<string>();
        var seen = new HashSet<MethodBase>();
        var queue = new Queue<MethodBase>(roots);
        while (queue.TryDequeue(out var method))
        {
            if (!seen.Add(method))
            {
                continue;
            }

            foreach (var member in MembersUsedBy(method))
            {
                var type = member as Type ?? member.DeclaringType;
                var name = type?.FullName ?? "";
                if (ForbiddenTypePrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)))
                {
                    violations.Add($"{method.DeclaringType?.FullName}.{method.Name} uses {name}.{member.Name}");
                }
                else if (member is MethodBase called && IsSwitchboard(called.Module.Assembly))
                {
                    queue.Enqueue(called);
                    if (called.DeclaringType is { } declaring && IsCompilerGenerated(declaring))
                    {
                        foreach (var sibling in MethodsOf(declaring))
                        {
                            queue.Enqueue(sibling);
                        }
                    }
                }
            }
        }

        return violations;
    }

    private static bool IsSwitchboard(Assembly assembly) => assembly.GetName().Name?.StartsWith("Switchboard.", StringComparison.Ordinal) == true;

    private static bool IsCompilerGenerated(Type type) => type.Name.Contains('<', StringComparison.Ordinal);

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(code => code.Value);

    /// <summary>The fields, methods and types a method's IL refers to.</summary>
    private static IEnumerable<MemberInfo> MembersUsedBy(MethodBase method)
    {
        var il = method.GetMethodBody()?.GetILAsByteArray();
        if (il is null)
        {
            yield break;
        }

        var typeArguments = method.DeclaringType?.IsGenericType == true ? method.DeclaringType.GetGenericArguments() : null;
        var methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
        var at = 0;
        while (at < il.Length)
        {
            short value = il[at++];
            if (value == 0xFE)
            {
                value = (short)(0xFE00 | il[at++]);
            }

            var code = OpCodesByValue[value];
            var size = OperandSize(code.OperandType, il, at);
            if (code.OperandType is OperandType.InlineField or OperandType.InlineMethod or OperandType.InlineTok or OperandType.InlineType)
            {
                if (Resolve(method.Module, BitConverter.ToInt32(il, at), typeArguments, methodArguments) is { } member)
                {
                    yield return member;
                }
            }

            at += size;
        }
    }

    private static MemberInfo? Resolve(Module module, int token, Type[]? typeArguments, Type[]? methodArguments)
    {
        try
        {
            return module.ResolveMember(token, typeArguments, methodArguments);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static int OperandSize(OperandType type, byte[] il, int at) => type switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, at)),
        _ => 4,
    };

    /// <summary>What the guard must catch: a process started in a helper, a socket opened in a lambda.</summary>
    private static class StartsAProcess
    {
        public static void Run() => Helper();

        public static Func<TcpClient> Connect() => () => new TcpClient("127.0.0.1", 1);

        private static void Helper() => Process.Start("true")?.Dispose();
    }
}
