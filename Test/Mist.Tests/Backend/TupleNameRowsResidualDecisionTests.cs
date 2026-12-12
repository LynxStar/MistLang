using System.Reflection;
using Mist.Backends.CSharpTranspiler.AmbientProvider;
using Mist.Tests.InteropFixtures.HeritageTupleNames;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class TupleNameRowsResidualDecisionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnnamedRowsNullabilityAttributeIsNotReadAsNames(bool metadataOnly)
    {
        using var metadata = AmbientProviderTestHelper.RuntimeResolvingContext(typeof(IPairs<>).Assembly.Location);
        var rows = new TupleNameRows();
        var control = Fixture(metadata, typeof(PlainSiblingInterfaces), metadataOnly);
        var unnamed = Fixture(metadata, typeof(NullabilityOnlyInterface), metadataOnly);

        Assert.NotNull(rows.OfInterface(control, control.GetInterfaces().Single(iface => iface.IsGenericType)));
        // The row's only attribute is NullableAttribute with flags [0, 0, 1], whose value decodes as three names, one per
        // tuple slot; only the attribute's identity keeps them from becoming element names.
        Assert.Null(rows.OfInterface(unnamed, Assert.Single(unnamed.GetInterfaces())));
    }

    private static Type Fixture(MetadataLoadContext metadata, Type fixture, bool metadataOnly)
    {
        return metadataOnly
            ? metadata.LoadFromAssemblyPath(fixture.Assembly.Location).GetType(fixture.FullName!)!
            : fixture;
    }
}