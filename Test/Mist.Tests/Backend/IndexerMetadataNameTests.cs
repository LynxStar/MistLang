using Mist.Backends.CSharpTranspiler.AmbientProvider;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Backend;

public sealed class IndexerMetadataNameTests
{
    [Fact]
    [Trait("Tier", "1")]
    public void ClrShellRetainsEventAndUnprojectableDeclarationNames()
    {
        var shell = Assert.IsAssignableFrom<MemberType>(TypeProjector.CreateShell(typeof(ClrNames), "Probe"));

        Assert.Contains("Item", shell.UnprojectedMemberNames);
        Assert.Contains("Indexer", shell.UnprojectedMemberNames);
        Assert.DoesNotContain("Slot", shell.UnprojectedMemberNames);
    }

    private sealed class ClrNames
    {
        public static event Action Item { add { } remove { } }

        private static int Indexer(int index)
        {
            return index;
        }

        [System.Runtime.CompilerServices.IndexerName("Slot")]
        public int this[int index] => Indexer(index);
    }
}