using Switchboard.TestSupport;

namespace Switchboard.Infrastructure.Tests;

public sealed class DependencyDirectionTests
{
    [Fact]
    public void Switchboard_Infrastructure_references_no_outer_layer()
    {
        var outward = LayerReferences.OutwardReferencesOf("Switchboard.Infrastructure");

        Assert.Empty(outward);
    }
}
