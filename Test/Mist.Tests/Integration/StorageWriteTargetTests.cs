using System.Reflection;
using Mist.ProgramModel.Construction.Binding.StorageWrites;
using Mist.Tests.Helpers;

namespace Mist.Tests.Integration;

[Trait("Tier", "4")]
public sealed class StorageWriteTargetTests : ProgramModelProbe
{
    public StorageWriteTargetTests() : base("mist-storage-write-target-")
    {
    }

    protected override string Fixtures => "";

    protected override string Preamble => "";

    [Fact]
    public void AViewAskedForInsideTheBodiesBeingSolvedIsRefusedOnceByTheSelectedTarget()
    {
        _ = Build("""
            namespace Probe;
            public class Pair<A, B>
            {
                private A first;
                private B second;
                public Pair<B, A>? Other;
                public Pair(A a, B b) { this.first = a; this.second = b; }
                public int Count() { return 2; }
                public void Turn()
                {
                    this.first = this.first;
                    if (this.Other is Pair<B, A> other) { other.Turn(); }
                }
                public int Ask(Pair<int, unknown> view)
                {
                    view.Turn();
                    return view.Count();
                }
            }
            """, out var binding);

        var refused = Assert.Single(binding);
        Assert.Equal(("MIST0395", 16), (refused.Number.Value, refused.Position().Start.Line));
        var target = typeof(StorageWriteTargetTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        Assert.All([typeof(StorageWriteLedger), typeof(StorageWriteSolution), typeof(StorageCollection), typeof(StorageAccesses), typeof(StorageWriteBody).GetInterfaces().Single()],
            type => Assert.Equal(target, type.Assembly.GetName().Name));
    }
}