using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class OwnedStructReturnTests
{
    [Theory]
    [InlineData(OwnershipKind.Borrowed, false, "MIST0508")]
    [InlineData(OwnershipKind.Frozen, false, "MIST0508")]
    [InlineData(OwnershipKind.Borrowed, true, "MIST0584")]
    [InlineData(OwnershipKind.Owned, false, null)]
    public void AnOwnedStructReturnMovesOnlyFromAnOwner(OwnershipKind tier, bool byReference, string? expected)
    {
        var model = new HandBuiltModel();
        var record = UsesFragments.Struct("Record", new MemberModifiers { IsOwned = true });
        var payload = HandBuiltModel.OwnedClass("Payload");
        record.FieldsList.Add(new Field("Own", payload, OwnershipKind.Owned, default) { DeclaringType = record });
        var input = LendFragments.Parameter("input", record, new ParameterModifier(false, byReference, tier));
        var body = HandBuiltModel.Block(new ReturnStatement(new LocalReferenceExpression(HandBuiltModel.Node(23), input), record));
        var method = new Method("Take", record, [input.Parameter!], new MemberModifiers { IsStatic = true })
        {
            Body = body,
            ReturnOwnership = OwnershipKind.Owned,
        };

        var diagnostics = model.Analyze(new OwnershipCheckAnalyzer(), body, [record, payload], member: method);

        if(expected is null)
        {
            Assert.Empty(diagnostics);
            return;
        }

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(expected, diagnostic.Number.Value);
        Assert.Equal(23, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }
}