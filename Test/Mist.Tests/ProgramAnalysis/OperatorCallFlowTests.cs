using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// An operator or a user-declared cast takes its operands at the tiers its parameters declare, as a method does, and a
/// type's own <c>Drop()</c> may hand back one of its fields owned.
/// </summary>
[Trait("Tier", "2")]
public sealed class OperatorCallFlowTests
{
    private static readonly MemberModifiers Static = DeclarationFragments.Public with { IsStatic = true };

    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("binary")]
    [InlineData("compound")]
    [InlineData("cast")]
    public void AnOwnedOperandIsMovedByTheOperator(string shape)
    {
        var a = Local("a", f.Engine, OwnershipKind.Owned);
        var e = Local("e", f.Engine, OwnershipKind.Owned);
        var plus = new Operator(OperatorKind.Plus, f.Int32, [Declared("a", f.Engine, OwnershipKind.Borrowed), Declared("e", f.Engine, OwnershipKind.Owned)], Static) { DeclaringType = f.Engine };
        var add = new Operator(OperatorKind.Plus, f.Int32, [Declared("n", f.Int32, OwnershipKind.Unrestricted), Declared("e", f.Engine, OwnershipKind.Owned)], Static) { DeclaringType = f.Engine };
        var n = Local("n", f.Int32);
        var toInt = new CastOperator(f.Int32, Declared("e", f.Engine, OwnershipKind.Owned), isImplicit: false, Static) { DeclaringType = f.Engine };
        Expression use = shape switch
        {
            "binary" => new BinaryExpression(HandBuiltModel.Node(), Ref(a), BinaryOperatorKind.Add, Ref(e), f.Int32) { Operator = plus },
            "compound" => new CompoundAssignmentExpression(HandBuiltModel.Node(), Ref(n), BinaryOperatorKind.Add, Ref(e), f.Int32, add, IncrementForm.None),
            _ => new CastExpression(HandBuiltModel.Node(), Ref(e), f.Int32, [new ConversionFunction(toInt, f.Engine, f.Int32)], f.Int32),
        };
        var body = HandBuiltModel.Block(Declare(a, New(f.Engine)), Declare(e, New(f.Engine)), Declare(n, HandBuiltModel.Literal(f.Int32, 1L)), Run(use), Run(CallOn(Ref(e, 37), f.Rev)));

        var diagnostic = Assert.Single(f.Model.Analyze(new OwnershipAnalyzer(), body));

        Assert.Equal("MIST0227", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Fact]
    public void ABorrowedOperandLeavesItsSourceLive()
    {
        var a = Local("a", f.Engine, OwnershipKind.Owned);
        var b = Local("b", f.Engine, OwnershipKind.Owned);
        var plus = new Operator(OperatorKind.Plus, f.Int32, [Declared("a", f.Engine, OwnershipKind.Borrowed), Declared("b", f.Engine, OwnershipKind.Frozen)], Static) { DeclaringType = f.Engine };
        var sum = new BinaryExpression(HandBuiltModel.Node(), Ref(a), BinaryOperatorKind.Add, Ref(b), f.Int32) { Operator = plus };
        var body = HandBuiltModel.Block(Declare(a, New(f.Engine)), Declare(b, New(f.Engine)), Run(sum), Run(CallOn(Ref(a), f.Rev)), Run(CallOn(Ref(b), f.Rev)));

        Assert.Empty(f.Model.Analyze(new OwnershipAnalyzer(), body));
    }

    [Fact]
    public void AnOperandTakenWhileAFrozenLeaseOfItIsLiveIsJudgedAsAMethodsArgumentIs()
    {
        IReadOnlyList<string> judged(bool asOperator)
        {
            var a = Local("a", f.Engine, OwnershipKind.Owned);
            var view = Local("view", f.Engine, OwnershipKind.Frozen);
            var parameter = Declared("a", f.Engine, OwnershipKind.Owned);
            Expression use = asOperator
                ? new UnaryExpression(HandBuiltModel.Node(37), UnaryOperatorKind.Negate, Ref(a, 37), f.Int32)
                {
                    Operator = new Operator(OperatorKind.Minus, f.Int32, [parameter], Static) { DeclaringType = f.Engine },
                }
                : Call(new Method("Negate", f.Int32, [parameter], Static), Ref(a, 37));
            var body = HandBuiltModel.Block(Declare(a, New(f.Engine)), Declare(view, Ref(a)), Run(use), Run(Access(Ref(view), f.Rpm)));
            return [.. f.Model.Analyze(new OwnershipAnalyzer(), body).Concat(f.Model.Analyze(new TierAnalyzer(), body)).Select(diagnostic => diagnostic.Number.Value)];
        }

        var call = judged(asOperator: false);

        Assert.NotEmpty(call);
        Assert.Equal(call, judged(asOperator: true));
    }

    [Theory]
    [InlineData("linear")]
    [InlineData("affine")]
    [InlineData("with owned")]
    public void ADropThatConsumesItsReceiverMayReturnItsFieldOwned(string shape)
    {
        var (holder, field) = shape switch
        {
            "linear" => (f.Rig, f.First),
            "affine" => (f.Pass, f.Held),
            _ => (f.Dog, f.Collar),
        };
        var drop = new Method("Drop", f.Engine, [], DeclarationFragments.Public with { IsOwned = true })
        {
            DeclaringType = holder,
            DeclaredThisTier = shape == "with owned" ? ThisTier.Owned : null,
            Body = DeclarationFragments.Returning(Access(This(holder), field, 37)),
        };
        holder.MethodsList.Add(drop);

        Assert.Empty(f.Model.Analyze(new OwnershipAnalyzer(), drop.Body, [holder], holder, drop));
    }

    [Fact]
    public void APlainOwnedTypesDropReturningItsFieldIsAMoveOutOfIt()
    {
        var drop = new Method("Drop", f.Engine, [], DeclarationFragments.Public with { IsOwned = true })
        {
            DeclaringType = f.Dog,
            Body = DeclarationFragments.Returning(Access(This(f.Dog), f.Collar, 37)),
        };
        f.Dog.MethodsList.Add(drop);

        var diagnostic = Assert.Single(f.Model.Analyze(new OwnershipAnalyzer(), drop.Body, [f.Dog], f.Dog, drop)
            .Concat(f.Model.Analyze(new SlotMoveAnalyzer(), drop.Body, [f.Dog], f.Dog, drop)));

        Assert.Equal("MIST0584", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Theory]
    [InlineData("binary")]
    [InlineData("unary")]
    [InlineData("compound")]
    public void AnOperatorResultNotDeclaredOwnedIsRefusedIntoAnOwnedBinding(string shape)
    {
        var a = Local("a", f.Engine, OwnershipKind.Owned);
        var b = Local("b", f.Engine, OwnershipKind.Owned);
        var c = Local("c", f.Engine, OwnershipKind.Owned);
        var plus = new Operator(OperatorKind.Plus, f.Engine, [Declared("a", f.Engine, OwnershipKind.Borrowed), Declared("b", f.Engine, OwnershipKind.Borrowed)], Static)
        {
            DeclaringType = f.Engine,
            DeclarationNode = HandBuiltModel.Node(30),
        };
        var negate = new Operator(OperatorKind.Minus, f.Engine, [Declared("a", f.Engine, OwnershipKind.Borrowed)], Static) { DeclaringType = f.Engine, DeclarationNode = HandBuiltModel.Node(30) };
        Statement use = shape switch
        {
            "binary" => Declare(c, new BinaryExpression(HandBuiltModel.Node(37), Ref(a), BinaryOperatorKind.Add, Ref(b), f.Engine) { Operator = plus }),
            "unary" => Declare(c, new UnaryExpression(HandBuiltModel.Node(37), UnaryOperatorKind.Negate, Ref(a), f.Engine) { Operator = negate }),
            _ => Run(new CompoundAssignmentExpression(HandBuiltModel.Node(37), Ref(a), BinaryOperatorKind.Add, Ref(b), f.Engine, plus, IncrementForm.None)),
        };
        var body = HandBuiltModel.Block(Declare(a, New(f.Engine)), Declare(b, New(f.Engine)), use);

        Assert.Equal(["MIST0264"], f.Model.Analyze(new OwnershipAnalyzer(), body).Select(found => found.Number.Value));
    }

    [Fact]
    public void AnotherMemberReturningAFieldOfThisOwnedIsAMoveOutOfIt()
    {
        var take = new Method("Take", f.Engine, [], DeclarationFragments.Public with { IsOwned = true })
        {
            DeclaringType = f.Rig,
            Body = DeclarationFragments.Returning(Access(This(f.Rig), f.First, 37)),
        };
        f.Rig.MethodsList.Add(take);

        var diagnostic = Assert.Single(f.Model.Analyze(new OwnershipAnalyzer(), take.Body, [f.Rig], f.Rig, take)
            .Concat(f.Model.Analyze(new SlotMoveAnalyzer(), take.Body, [f.Rig], f.Rig, take)));

        Assert.Equal("MIST0584", diagnostic.Number.Value);
    }

    private static Parameter Declared(string name, IMistType type, OwnershipKind ownership)
    {
        return new Parameter(name, type, new ParameterModifier(false, false, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(30) };
    }
}