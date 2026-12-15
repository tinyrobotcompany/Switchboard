using System.Text.Json;
using Switchboard.Domain.Plans;

namespace Switchboard.Domain.Tests.Plans;

/// <summary>A workflow version is any integral number from 1 to Int32's maximum, read exactly, never through a double.</summary>
public sealed class PlanWorkflowVersionTests
{
    [Theory]
    [InlineData("1", 1)]
    [InlineData("1.0", 1)]
    [InlineData("2147483647", 2147483647)]
    public void An_integral_version_is_read(string version, int expected)
    {
        Assert.True(PlanWorkflow.TryVersion(JsonDocument.Parse($$"""{ "version": {{version}} }""").RootElement, out var read));
        Assert.Equal(expected, read);
    }

    [Theory]
    [InlineData("1.5")]
    [InlineData("1.0000000000000001")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("2147483648")]
    [InlineData("1e400")]
    [InlineData("\"1\"")]
    public void Anything_else_is_not_a_version(string version)
    {
        Assert.False(PlanWorkflow.TryVersion(JsonDocument.Parse($$"""{ "version": {{version}} }""").RootElement, out _));
    }
}
