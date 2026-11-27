using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// An extension block's receiver of an owned value stands where <c>this</c> stands, so it is as readonly as a class's
/// <c>this</c>: it is not reassigned, replaced, bound to a <c>ref</c> local or passed by <c>ref</c>, at any tier.
/// </summary>
[Trait("Tier", "2")]
public sealed class ReceiverRebindingTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly StructType token;

    public ReceiverRebindingTests()
    {
        token = new StructType("Token", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { Discipline = SubstructuralDiscipline.Linear },
        };
        _ = Hold(token, "Id", f.Int32);
    }

    [Theory]
    [InlineData("an owned class", ThisTier.Owned)]
    [InlineData("an owned class", null)]
    [InlineData("a linear struct", ThisTier.Owned)]
    [InlineData("a linear struct", ThisTier.Borrowed)]
    public void AnOwnedValuesReceiverIsNotReassigned(string receiver, ThisTier? tier)
    {
        var type = receiver == "an owned class" ? (IMistType)f.Ticket : token;

        var refused = Assert.Single(Positions(type, tier, self => Run(Assign(Ref(self), New(type)))));

        Assert.Equal("MIST0207", refused.Number.Value);
        Assert.Contains("Readonly receiver 'self' cannot be reassigned", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("an ordinary class")]
    [InlineData("a copyable owned struct")]
    public void AReceiverThatHoldsNoOwnedValueIsAssignedLikeAnyLocal(string receiver)
    {
        var type = receiver == "an ordinary class" ? (IMistType)f.Counter : f.Vec2;

        Assert.Empty(Positions(type, null, self => Run(Assign(Ref(self), New(type)))));
    }

    [Theory]
    [InlineData("replaced")]
    [InlineData("bound to ref local 's'")]
    [InlineData("passed as a ref argument")]
    public void AnOwnedValuesReceiverIsNotReplacedOrLentByLocation(string action)
    {
        var reset = Static("Reset", f.Void, new Parameter("r", f.Ticket, new ParameterModifier(false, true, OwnershipKind.Borrowed, ByRefDirection.Ref)));

        var refused = Assert.Single(Positions(f.Ticket, ThisTier.Frozen, self => action switch
        {
            "replaced" => Run(new ReplaceExpression(HandBuiltModel.Node(), Ref(self), New(f.Ticket), f.Ticket)),
            "bound to ref local 's'" => Declare(new LocalVariable("s", f.Ticket) { IsRef = true }, Ref(self)),
            _ => Run(Pass(reset, Ref(self))),
        }));

        Assert.Equal("MIST0207", refused.Number.Value);
        Assert.Contains($"Readonly receiver 'self' cannot be {action}", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AReadonlyRefLocalMayStillNameTheReceiver()
    {
        Assert.Empty(Positions(f.Ticket, ThisTier.Frozen, self => Declare(new LocalVariable("s", f.Ticket) { IsRef = true, IsReadonly = true }, Ref(self))));
    }

    [Theory]
    [InlineData("bound to ref local 's'")]
    [InlineData("passed as a ref argument")]
    public void AClassesThisIsNotLentByLocation(string action)
    {
        var reset = Static("Reset", f.Void, new Parameter("r", f.Ticket, new ParameterModifier(false, true, OwnershipKind.Borrowed, ByRefDirection.Ref)));
        Statement statement = action == "passed as a ref argument"
            ? Run(Pass(reset, This(f.Ticket)))
            : Declare(new LocalVariable("s", f.Ticket) { IsRef = true }, This(f.Ticket));
        var member = f.Body(f.Ticket, "M", null, statement);

        var refused = Assert.Single(f.Model.Analyze(new PositionAnalyzer(), member.Body, member: member));

        Assert.Equal("MIST0207", refused.Number.Value);
        Assert.Contains($"Readonly receiver 'this' cannot be {action}", refused.Message, StringComparison.Ordinal);
    }

    private IReadOnlyList<Diagnostic> Positions(IMistType type, ThisTier? tier, Func<LocalVariable, Statement> statement)
    {
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = type, Receiver = new LocalVariable("self", type) { IsReceiver = true } };
        var member = new Method("Re", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringBlock = block,
            DeclaredThisTier = tier,
            Body = HandBuiltModel.Block(statement(block.Receiver!)),
            DeclarationNode = HandBuiltModel.Node(),
        };
        block.MethodsList.Add(member);

        return f.Model.Analyze(new PositionAnalyzer(), member.Body, member: member);
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}