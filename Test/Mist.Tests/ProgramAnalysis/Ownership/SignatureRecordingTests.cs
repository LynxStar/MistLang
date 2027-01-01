using Mist.ProgramAnalysis.Ownership;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "1")]
public sealed class SignatureRecordingTests
{
    [Fact]
    public void InterleavedChecksRecordOnlyTheirOwnReadsOfTheSameTables()
    {
        var members = new Dictionary<object, MemberSignature>();
        var signatures = new Signatures(members, members, members);
        var first = new List<Asked>();
        var second = new List<Asked>();
        var outer = signatures.Recording(first);
        var key = new object();
        _ = outer.Of(key);
        _ = outer.Recording(second).OfGetter(key);
        _ = signatures.Of(key);
        _ = outer.OfSetter(key);

        Assert.Equal(2, first.Count);
        var nested = Assert.Single(second);
        members[key] = MemberSignature.Nothing with { Readonly = true };
        Assert.False(nested.Holds);
        Assert.All(first, read => Assert.False(read.Holds));
    }
}