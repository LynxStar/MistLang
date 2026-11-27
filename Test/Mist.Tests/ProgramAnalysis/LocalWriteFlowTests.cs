using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 2.4's write side over hand-built bodies: writing a local writes its own place, so a lease
/// that keeps the old value refuses it; a lease target moves nothing and lends from its new value; and a lease never
/// holds a value nothing owns.
/// </summary>
[Trait("Tier", "2")]
public sealed class LocalWriteFlowTests
{
    private readonly OwnedSlotFragments f = new();

    [Fact]
    public void AnInferredViewKeepsTheOldValueSoItsLenderCannotBeRebound()
    {
        var a = Local("a", f.Engine, OwnershipKind.Owned);
        var view = Local("view", f.Engine, infers: true);

        var found = Analyze(
            Declare(a, New(f.Engine)), Declare(view, Ref(a)), Run(CallOn(Ref(a), f.Rev)), Run(Assign(Ref(a, 37), New(f.Engine))), Run(Pass(Read(), Ref(view))));

        Assert.Equal(["MIST0229"], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
        Assert.Contains("readonly ref", found[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnInferredViewStillSeesItsLenderChangeInPlace()
    {
        var a = Local("a", f.Engine, OwnershipKind.Owned);
        var view = Local("view", f.Engine, infers: true);

        Assert.Empty(Analyze(Declare(a, New(f.Engine)), Declare(view, Ref(a)), Run(CallOn(Ref(a), f.Rev)), Run(Pass(Read(), Ref(view)))));
    }

    [Theory]
    [InlineData(OwnershipKind.Frozen, false, true)]
    [InlineData(OwnershipKind.Borrowed, false, true)]
    [InlineData(OwnershipKind.Unrestricted, true, false)]
    public void ADeclaredLeaseOfTheOldValueRefusesRebindingItsLender(OwnershipKind tier, bool readonlyRef, bool refused)
    {
        var a = Local("a", f.Engine, OwnershipKind.Owned);
        var lease = new LocalVariable("lease", f.Engine) { Ownership = tier, WrittenOwnership = tier, IsRef = readonlyRef, IsReadonly = readonlyRef };

        var found = Analyze(Declare(a, New(f.Engine)), Declare(lease, Ref(a)), Run(Assign(Ref(a, 37), New(f.Engine))), Run(Pass(Read(), Ref(lease))));

        Assert.Equal(refused ? ["MIST0229"] : [], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALeaseTargetMovesNothingAndLendsFromItsNewValue(bool changeTheNewLender)
    {
        var a = Local("a", f.Engine, OwnershipKind.Owned);
        var b = Local("b", f.Engine, OwnershipKind.Owned);
        var view = new LocalVariable("view", f.Engine) { Ownership = OwnershipKind.Frozen, WrittenOwnership = OwnershipKind.Frozen };
        Statement[] after = changeTheNewLender
            ? [Run(CallOn(Ref(b), f.Rev, 37))]
            : [Run(CallOn(Ref(a), f.Rev)), Run(Pass(Read(), Ref(b))), Run(Pass(Read(), Ref(view)))];

        var found = Analyze([Declare(a, New(f.Engine)), Declare(b, New(f.Engine)), Declare(view, Ref(a)), Run(Assign(Ref(view), Ref(b))), .. after]);

        Assert.Equal(changeTheNewLender ? ["MIST0229"] : [], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Fact]
    public void AWriteThroughARefLocalMovesIntoTheStorageItNames()
    {
        var a = Local("a", f.Engine, OwnershipKind.Owned);
        var b = Local("b", f.Engine, OwnershipKind.Owned);
        var r = new LocalVariable("r", f.Engine) { IsRef = true };

        var found = Analyze(Declare(a, New(f.Engine)), Declare(b, New(f.Engine)), Declare(r, Ref(a)), Run(Assign(Ref(r), Ref(b))), Run(Pass(Keep(), Ref(b, 37))));

        Assert.Equal(["MIST0227"], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.Contains("'b'", found[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ACoalescingStoreMovesOnItsAbsentBranch()
    {
        var e = Local("e", f.Engine, OwnershipKind.Owned);
        var optional = f.Model.Interner.GetOrCreateUnionType([f.Engine, f.Void]);
        var o = Local("o", optional, OwnershipKind.Owned);
        var store = new AssignmentExpression(HandBuiltModel.Node(), Ref(o), Ref(e), optional, isCoalescing: true);

        var found = Analyze(Declare(e, New(f.Engine)), Declare(o, New(f.Engine)), Run(store), Run(Pass(Keep(), Ref(e, 37))));

        Assert.Equal(["MIST0227"], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("a construction", true)]
    [InlineData("a construction assigned", true)]
    [InlineData("an element of a consumed tuple", true)]
    [InlineData("an owned local", false)]
    public void ADeclaredLeaseNeverHoldsAValueNothingOwns(string value, bool refused)
    {
        var e = Local("e", f.Engine, OwnershipKind.Owned);
        var lease = new LocalVariable("x", f.Engine) { Ownership = OwnershipKind.Borrowed, WrittenOwnership = OwnershipKind.Borrowed };
        var pairType = Tuple(f.Engine, f.Int32);
        var pair = Local("pair", pairType, OwnershipKind.Owned);
        var n = Local("n", f.Int32);
        Statement[] statements = value switch
        {
            "a construction" => [Declare(lease, New(f.Engine))],
            "a construction assigned" => [Declare(e, New(f.Engine)), Declare(lease, Ref(e)), Run(Assign(Ref(lease), New(f.Engine)))],
            "an element of a consumed tuple" => [Declare(e, New(f.Engine)), Declare(lease, Ref(e)), Declare(n, HandBuiltModel.Literal(f.Int32, 1L)),
                Declare(pair, Literal(pairType, New(f.Engine), HandBuiltModel.Literal(f.Int32, 1L))), Run(Assign(Literal(pairType, Ref(lease), Ref(n)), Ref(pair)))],
            _ => [Declare(e, New(f.Engine)), Declare(lease, Ref(e))],
        };

        var found = Analyze(statements);

        Assert.Equal(refused ? ["MIST0568"] : [], found.Select(diagnostic => diagnostic.Number.Value));
    }

    private IReadOnlyList<Diagnostic> Analyze(params Statement[] statements)
    {
        return f.Model.Analyze(new OwnershipAnalyzer(), HandBuiltModel.Block(statements));
    }

    private Method Keep()
    {
        return Static("Keep", f.Void, Declared("e", f.Engine, OwnershipKind.Owned));
    }

    private Method Read()
    {
        return Static("Read", f.Void, new Parameter("e", f.Engine, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted))
        {
            DeclarationNode = DeclarationFragments.At<ParameterNode>(37),
        });
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    private static Parameter Declared(string name, IMistType type, OwnershipKind ownership)
    {
        return new Parameter(name, type, new ParameterModifier(false, false, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(37) };
    }
}