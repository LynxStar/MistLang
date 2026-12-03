using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReceiverRebindingTests
{
    private readonly OwnedSlotFragments f = new();

    [Fact]
    public void AnOrdinaryReceiverIsAssignedLikeAnyLocal()
    {
        var value = new NewExpression(HandBuiltModel.Node(), f.Counter, [], null, [], []);

        Assert.Empty(Positions(f.Counter, null, self => Run(Assign(Ref(self), value))));
    }

    [Fact]
    public void AReadonlyRefLocalMayStillNameTheReceiver()
    {
        Assert.Empty(Positions(f.Ticket, ThisTier.Frozen, self => Declare(new LocalVariable("s", f.Ticket) { IsRef = true, IsReadonly = true }, Ref(self))));
    }

    private IReadOnlyList<Diagnostic> Positions(IMistType type, ThisTier? tier, Func<LocalVariable, Statement> statement)
    {
        var receiver = new LocalVariable("self", type) { IsReceiver = true };
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = type, Receiver = receiver };
        var member = new Method("Re", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringBlock = block,
            DeclaredThisTier = tier,
            Body = HandBuiltModel.Block(statement(receiver)),
            DeclarationNode = HandBuiltModel.Node(),
        };
        block.MethodsList.Add(member);

        return f.Model.Analyze(new PositionAnalyzer(), member.Body, member: member);
    }
}