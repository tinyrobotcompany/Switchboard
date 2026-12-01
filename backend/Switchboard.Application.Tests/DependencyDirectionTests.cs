using Switchboard.TestSupport;

namespace Switchboard.Application.Tests;

public sealed class DependencyDirectionTests
{
    [Fact]
    public void Switchboard_Application_references_no_outer_layer()
    {
        var outward = LayerReferences.OutwardReferencesOf("Switchboard.Application");

        Assert.Empty(outward);
    }
}
