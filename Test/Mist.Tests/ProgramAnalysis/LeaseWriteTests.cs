using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A <c>frozen</c> or <c>readonly ref</c> lease only reads what it lends: every write of a field reached through one, at any
/// depth and of an owned or a copyable field, is refused once (MIST0570), whether the lease is a parameter, a declared local, a
/// pattern variable or a <c>with</c> view of it, and the same write through a <c>borrowed</c> lease is admitted. A write another
/// rule already answers draws nothing here.
/// </summary>
[Trait("Tier", "2")]
public sealed class LeaseWriteTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType car;
    private readonly Field main;
    private readonly Field gear;
    private readonly Method inc;
    private readonly Method parse;

    public LeaseWriteTests()
    {
        car = Class("Car", new MemberModifiers { IsOwned = true });
        main = Hold(car, "Main", f.Engine);
        gear = Hold(car, "Gear", f.Int32);
        inc = Static("Inc", f.Void, new Parameter("n", f.Int32, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Unrestricted, ByRefDirection.Ref)));
        parse = Static("Parse", f.Void, new Parameter("n", f.Int32, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Unrestricted, ByRefDirection.Out)));
    }

    [Theory]
    [InlineData("store into a copyable field")]
    [InlineData("store into an owned field")]
    [InlineData("store two fields down")]
    [InlineData("compound assignment")]
    [InlineData("increment")]
    [InlineData("swap of a copyable field")]
    [InlineData("replace of a copyable field")]
    [InlineData("bare ref argument")]
    [InlineData("out argument")]
    [InlineData("writable ref local")]
    public void AWriteThroughAFrozenParameterIsRefusedOnceAndThroughABorrowedOneAdmitted(string form)
    {
        Assert.Equal("MIST0570", Assert.Single(Writes(Through(OwnershipKind.Frozen, form))).Number.Value);
        Assert.Empty(Writes(Through(OwnershipKind.Borrowed, form)));
    }

    [Fact]
    public void TheRefusalNamesTheWriteThePathAndTheLease()
    {
        var refused = Assert.Single(Writes(Through(OwnershipKind.Frozen, "increment")));

        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
        Assert.Contains("Cannot increment 'c.Gear'", refused.Message, StringComparison.Ordinal);
        Assert.Contains("frozen parameter 'c'", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(OwnershipKind.Frozen, true)]
    [InlineData(OwnershipKind.Borrowed, false)]
    public void ADeclaredLocalLeaseIsJudgedByItsTier(OwnershipKind tier, bool refused)
    {
        var o = Local("o", car, OwnershipKind.Owned);
        var x = Local("x", car, tier);

        var found = Writes(HandBuiltModel.Block(Declare(o, New(car)), Declare(x, Ref(o)), Run(Assign(Access(Access(Ref(x), main), f.Rpm, 37), Number(4)))));

        Assert.Equal(refused, found.Any(diagnostic => diagnostic.Number.Value == "MIST0570"));
    }

    [Fact]
    public void AReadonlyRefLocalOrParameterOnlyReads()
    {
        var o = Local("o", car, OwnershipKind.Owned);
        var x = new LocalVariable("x", car) { IsRef = true, IsReadonly = true };
        var p = Bound(new Parameter("p", car, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) });

        _ = Assert.Single(Writes(HandBuiltModel.Block(Declare(o, New(car)), Declare(x, Ref(o)), Run(Assign(Access(Ref(x), gear, 37), Number(4))))));
        _ = Assert.Single(Writes(HandBuiltModel.Block(Run(Call(inc, Access(Ref(p), gear, 37))))));
    }

    [Fact]
    public void AStoreThroughAReadonlyRefParameterIsLeftToTheReadonlyParameterRule()
    {
        var p = Bound(new Parameter("p", car, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) });

        Assert.Empty(Writes(HandBuiltModel.Block(Run(Assign(Access(Ref(p), gear, 37), Number(4))))));
    }

    [Theory]
    [InlineData(OwnershipKind.Frozen, true)]
    [InlineData(OwnershipKind.Borrowed, false)]
    public void APatternVariableIsALeaseOfItsScrutinee(OwnershipKind tier, bool refused)
    {
        var c = Lease("c", tier);
        var k = Local("k", car);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(c), new TypeTestPattern(HandBuiltModel.Node(), car, k), f.Model.Type("Boolean"));
        var body = HandBuiltModel.Block(Run(test), Run(Assign(Access(Ref(k), gear, 37), Number(3))));

        Assert.Equal(refused, Writes(body).Count == 1);
    }

    [Theory]
    [InlineData(OwnershipKind.Frozen, true)]
    [InlineData(OwnershipKind.Borrowed, false)]
    public void AWithViewOfAFieldIsALeaseThroughItsHolder(OwnershipKind tier, bool refused)
    {
        var c = Lease("c", tier);
        var m = Local("m", f.Engine, infers: true);
        var body = HandBuiltModel.Block(new WithBlockStatement(Access(Ref(c), main), HandBuiltModel.Block(Run(Assign(Access(Ref(m), f.Rpm, 37), Number(4)))), m));

        Assert.Equal(refused, Writes(body).Count == 1);
    }

    [Fact]
    public void AWritableRefLocalOverTheLeaseItselfIsThatLease()
    {
        var c = Lease("c", OwnershipKind.Frozen);
        var r = new LocalVariable("r", car) { IsRef = true };

        _ = Assert.Single(Writes(HandBuiltModel.Block(Declare(r, Ref(c)), Run(Assign(Access(Ref(r), gear, 37), Number(4))))));
    }

    [Fact]
    public void WritesOtherRulesAnswerAreNotReportedAgain()
    {
        var c = Lease("c", OwnershipKind.Frozen);
        var spare = Local("spare", f.Engine, OwnershipKind.Owned);
        var rotate = Static("Rotate", f.Void, new Parameter("s", f.Engine, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Borrowed, ByRefDirection.Ref)));
        var peek = f.Body(car, "Peek", ThisTier.Frozen, Run(Assign(Access(This(car), gear, 37), Number(7))));

        Assert.Empty(Writes(HandBuiltModel.Block(Run(Call(rotate, Access(Ref(c), main, 37))))));
        Assert.Empty(Writes(HandBuiltModel.Block(Declare(spare, New(f.Engine)), Run(new SwapExpression(HandBuiltModel.Node(37), Access(Ref(c), main), Ref(spare), f.Void)))));
        Assert.Empty(f.Model.Analyze(new LeaseWriteAnalyzer(), peek.Body!, member: peek));
        Assert.Empty(Writes(HandBuiltModel.Block(Run(Assign(Ref(c), New(car))))));
    }

    [Fact]
    public void AnInferredCopyOfAFrozenLeaseThatIsWrittenIsRefusedOnceByInference()
    {
        var c = Lease("c", OwnershipKind.Frozen);
        var s = Local("s", car, infers: true);
        var body = HandBuiltModel.Block(Declare(s, new CloneExpression(HandBuiltModel.Node(), Ref(c)) { PendingInto = s }), Run(Assign(Access(Ref(s), gear, 37), Number(4))));

        var found = Writes(body).Concat(f.Model.Analyze(new TierInferenceAnalyzer(), body)).ToList();

        Assert.Equal("MIST0569", Assert.Single(found).Number.Value);
    }

    private Block Through(OwnershipKind tier, string form)
    {
        var c = Lease("c", tier);
        var d = Lease("d", OwnershipKind.Borrowed);
        var n = Local("n", f.Int32);
        var r = new LocalVariable("r", f.Int32) { IsRef = true };
        Statement written = form switch
        {
            "store into a copyable field" => Run(Assign(Access(Ref(c), gear, 37), Number(4))),
            "store into an owned field" => Run(Assign(Access(Ref(c), main, 37), New(f.Engine))),
            "store two fields down" => Run(Assign(Access(Access(Ref(c), main), f.Rpm, 37), Number(5))),
            "compound assignment" => Run(Compound(Access(Ref(c), gear, 37), IncrementForm.None)),
            "increment" => Run(Compound(Access(Ref(c), gear, 37), IncrementForm.Postfix)),
            "swap of a copyable field" => Run(new SwapExpression(HandBuiltModel.Node(), Access(Ref(c), gear, 37), Access(Ref(d), gear), f.Void)),
            "replace of a copyable field" => Declare(n, new ReplaceExpression(HandBuiltModel.Node(), Access(Ref(c), gear, 37), Number(5), f.Int32)),
            "bare ref argument" => Run(Call(inc, Access(Ref(c), gear, 37))),
            "out argument" => Run(Call(parse, Access(Ref(c), gear, 37))),
            _ => Declare(r, Access(Ref(c), gear, 37)),
        };

        return HandBuiltModel.Block(written);
    }

    private IReadOnlyList<Diagnostic> Writes(Block body)
    {
        return f.Model.Analyze(new LeaseWriteAnalyzer(), body);
    }

    private LocalVariable Lease(string name, OwnershipKind tier)
    {
        return Bound(new Parameter(name, car, new ParameterModifier(IsReadonly: false, IsRef: false, tier)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) });
    }

    private CompoundAssignmentExpression Compound(Expression target, IncrementForm form)
    {
        return new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, Number(1), f.Int32, null, form);
    }

    private LiteralExpression Number(long value)
    {
        return HandBuiltModel.Literal(f.Int32, value);
    }
}