using Mist.ProgramModel.Construction.Binding;

namespace Mist.Tests.Semantics;

public sealed partial class StorageWriteSummaryTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ACallBackAtRotatedArgumentsWritesEveryParameterTheRotationReaches(int members)
    {
        var ring = new Generic("Ring", "A", "B", "C");
        var parameters = ring.Type.TypeParametersList;
        var rotated = Interner.GetOrCreateConstructedType(ring.Type, [parameters[1], parameters[2], parameters[0]]);
        var turns = Enumerable.Range(0, members).Select(i => ring.Method($"Turn{i}", [], null)).ToArray();

        for(var i = 0; i < members; i++)
        {
            var next = turns[(i + 1) % members];
            turns[i].Body!.Statements = Body(
                Call(Callee(Local("other", rotated), next), next),
                Assign(ring.ValueOf(This(ring.Type)), ring.ValueOf(This(ring.Type)))).Statements;
        }

        var writes = Solve(ring.Roots(turns));

        Assert.All(turns, turn => Assert.Equal(Set([.. parameters]), writes[(turn, StorageAccess.Read)]));
    }
}