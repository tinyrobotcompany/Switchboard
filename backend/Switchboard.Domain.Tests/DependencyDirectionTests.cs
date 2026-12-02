using Switchboard.TestSupport;

namespace Switchboard.Domain.Tests;

public sealed class DependencyDirectionTests
{
    [Fact]
    public void Switchboard_Domain_references_no_outer_layer()
    {
        var outward = LayerReferences.OutwardReferencesOf("Switchboard.Domain");

        Assert.Empty(outward);
    }
}
