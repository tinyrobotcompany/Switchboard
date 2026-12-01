using Switchboard.TestSupport;

namespace Switchboard.Api.Tests;

public sealed class DependencyDirectionTests
{
    [Fact]
    public void Switchboard_Api_references_no_outer_layer()
    {
        var outward = LayerReferences.OutwardReferencesOf("Switchboard.Api");

        Assert.Empty(outward);
    }
}
