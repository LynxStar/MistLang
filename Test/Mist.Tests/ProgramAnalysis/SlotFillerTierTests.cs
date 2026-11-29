using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 5.1 at an abstract slot: a call through it on a constrained type parameter runs whichever member
/// of an owned type fills it, so it needs the most <c>this</c> access any such filler in the program needs. Each row is a
/// kind of slot or filler; a kind added later belongs here.
/// </summary>
public sealed class SlotFillerTierTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly AbstractType rev = new("IRev", "Probe", new Scope(null), null, null);
    private readonly Method slot;

    public SlotFillerTierTests()
    {
        slot = new Method("Rev", f.Void, [], DeclarationFragments.Public) { DeclaringType = rev };
        rev.MethodsList.Add(slot);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("a borrowed filler", ThisTier.Borrowed)]
    [InlineData("a frozen filler beside a borrowed one", ThisTier.Borrowed)]
    [InlineData("a readonly ref filler", ThisTier.ReadonlyRef)]
    [InlineData("a filler that consumes this", ThisTier.None)]
    [InlineData("a borrowed filler on an ordinary type", ThisTier.None)]
    [InlineData("no filler", ThisTier.None)]
    [InlineData("a slot inherited through an abstract that extends its own", ThisTier.Borrowed)]
    [InlineData("a filler inherited from an owned base class", ThisTier.Borrowed)]
    [InlineData("a filler a conformance maps", ThisTier.Borrowed)]
    [InlineData("a linear filler", ThisTier.Borrowed)]
    [InlineData("an owned struct filler", ThisTier.Borrowed)]
    [InlineData("an affine filler", ThisTier.Borrowed)]
    [InlineData("a filler on a generic owned type", ThisTier.Borrowed)]
    [InlineData("a generic slot", ThisTier.Borrowed)]
    public void ACallThroughASlotNeedsWhatTheNeediestOwnedFillerNeeds(string shape, ThisTier needed)
    {
        var types = new List<MistType>();
        ClassType conforming(string name, MemberModifiers? modifiers = null)
        {
            var type = Class(name, modifiers ?? new MemberModifiers { IsOwned = true });
            type.BaseAbstractTypes.Add(rev);
            types.Add(type);
            return type;
        }

        switch(shape)
        {
            case "a borrowed filler":
                _ = f.Method(conforming("Motor"), "Rev", ThisTier.Borrowed);
                break;
            case "a frozen filler beside a borrowed one":
                _ = f.Method(conforming("Quiet"), "Rev", ThisTier.Frozen);
                _ = f.Method(conforming("Loud"), "Rev", ThisTier.Borrowed);
                break;
            case "a readonly ref filler":
                _ = f.Method(conforming("Motor"), "Rev", ThisTier.ReadonlyRef);
                break;
            case "a filler that consumes this":
                _ = f.Method(conforming("Motor"), "Rev", ThisTier.Owned);
                break;
            case "a borrowed filler on an ordinary type":
                _ = f.Method(conforming("Plain", new MemberModifiers()), "Rev", ThisTier.Borrowed);
                break;
            case "a slot inherited through an abstract that extends its own":
                var derived = new AbstractType("IDerived", "Probe", new Scope(null), null, null);
                derived.BaseAbstractTypes.Add(rev);
                var motor = Class("Motor", new MemberModifiers { IsOwned = true });
                motor.BaseAbstractTypes.Add(derived);
                types.Add(motor);
                _ = f.Method(motor, "Rev", ThisTier.Borrowed);
                break;
            case "a filler inherited from an owned base class":
                var holder = Class("Base", new MemberModifiers { IsOwned = true });
                types.Add(holder);
                _ = f.Method(holder, "Rev", ThisTier.Borrowed);
                conforming("Motor").BaseType = holder;
                break;
            case "a filler a conformance maps":
                var mapped = Class("Motor", new MemberModifiers { IsOwned = true });
                types.Add(mapped);
                var spin = f.Method(mapped, "Spin", ThisTier.Borrowed);
                mapped.ConformancesList.Add(new ConformanceDeclaration(mapped, rev, "Probe", [new MethodMapping(spin, slot, mapped)], [], HandBuiltModel.Node()));
                break;
            case "a linear filler":
                _ = f.Method(conforming("Tok", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear }), "Rev", ThisTier.Borrowed);
                break;
            case "an affine filler":
                _ = f.Method(conforming("Tok", new MemberModifiers { Discipline = SubstructuralDiscipline.Affine }), "Rev", ThisTier.Borrowed);
                break;
            case "a filler on a generic owned type":
                var box = conforming("Box");
                _ = DeclarationFragments.Parameter(box, box.Scope, "U");
                _ = f.Method(box, "Rev", ThisTier.Borrowed);
                break;
            case "a generic slot":
                _ = DeclarationFragments.Parameter(slot, new Scope(null), "U");
                var filler = f.Method(conforming("Motor"), "Rev", ThisTier.Borrowed);
                _ = DeclarationFragments.Parameter(filler, new Scope(null), "U");
                break;
            case "an owned struct filler":
                var value = new StructType("Ms", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
                {
                    Modifiers = DeclarationFragments.Public with { IsOwned = true },
                };
                value.BaseAbstractTypes.Add(rev);
                _ = Hold(value, "E", f.Engine);
                types.Add(value);
                _ = f.Method(value, "Rev", ThisTier.Borrowed);
                break;
        }

        f.Model.Model.Clones = new CloneDerivation([.. types, f.Engine]);
        using var entered = FlowGraphs.Enter(f.Model.Model);

        Assert.Equal(needed, new ThisTiers().Required(slot));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("a type parameter constrained owned", ThisTier.Borrowed)]
    [InlineData("a type parameter constrained linear, which the owned filler cannot close", ThisTier.Frozen)]
    [InlineData("a type parameter constrained affine, which only the linear filler can close", ThisTier.Frozen)]
    [InlineData("a type parameter constrained to another instantiation of the abstract", ThisTier.None)]
    [InlineData("an unconstrained type parameter", ThisTier.None)]
    [InlineData("the abstract type", ThisTier.None)]
    [InlineData("the owned filler's own type", ThisTier.Borrowed)]
    [InlineData("the linear filler's own type", ThisTier.Frozen)]
    public void ACallThroughASlotCountsOnlyTheFillersItsReceiverCanBe(string receiver, ThisTier needed)
    {
        var generic = new AbstractType("IGauge<>", "Probe", new Scope(null), null, null);
        var u = DeclarationFragments.Parameter(generic, generic.Scope, "U");
        var read = new Method("Read", f.Void, [new Parameter("u", u)], DeclarationFragments.Public) { DeclaringType = generic };
        generic.MethodsList.Add(read);
        var asInt = f.Model.Interner.GetOrCreateConstructedType(generic, [f.Int32]);
        var asString = f.Model.Interner.GetOrCreateConstructedType(generic, [f.Model.Type("String")]);
        var motor = Class("Motor", new MemberModifiers { IsOwned = true });
        motor.BaseAbstractTypes.Add(rev);
        motor.BaseAbstractTypes.Add(asString);
        _ = f.Method(motor, "Rev", ThisTier.Borrowed);
        _ = f.Method(motor, "Read", ThisTier.Borrowed, new Parameter("u", f.Model.Type("String")));
        var tok = Class("Tok", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        tok.BaseAbstractTypes.Add(rev);
        tok.BaseAbstractTypes.Add(asInt);
        _ = f.Method(tok, "Rev", ThisTier.Frozen);
        _ = f.Method(tok, "Read", ThisTier.Frozen, new Parameter("u", f.Int32));
        var host = Class("Program", default);
        var t = DeclarationFragments.Parameter(host, host.Scope, "T");
        var called = slot;
        IMistType held = t;
        switch(receiver)
        {
            case "a type parameter constrained owned":
                t.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
                break;
            case "a type parameter constrained linear, which the owned filler cannot close":
                t.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
                break;
            case "a type parameter constrained affine, which only the linear filler can close":
                t.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Affine));
                break;
            case "a type parameter constrained to another instantiation of the abstract":
                t.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Affine));
                t.ConstraintsList.Add(new TypeConstraint(asInt));
                called = new Method("Read", f.Void, [new Parameter("u", f.Int32)], DeclarationFragments.Public) { DeclaringType = generic, SourceDeclaration = read };
                tok.MethodsList.Clear();
                tok.MethodsList.Add(new Method("Read", f.Void, [new Parameter("u", f.Int32)], DeclarationFragments.Public) { DeclaringType = tok, DeclaredThisTier = ThisTier.None });
                break;
            case "the abstract type":
                held = rev;
                break;
            case "the owned filler's own type":
                held = motor;
                break;
            case "the linear filler's own type":
                held = tok;
                break;
        }

        t.ConstraintsList.Add(new TypeConstraint(rev));
        f.Model.Model.Clones = new CloneDerivation([motor, tok, host]);
        using var entered = FlowGraphs.Enter(f.Model.Model);

        Assert.Equal(needed, new ThisTiers().Required(called, held));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(ThisTier.Borrowed, ThisTier.Borrowed)]
    [InlineData(ThisTier.Frozen, ThisTier.Frozen)]
    [InlineData(ThisTier.ReadonlyRef, ThisTier.ReadonlyRef)]
    [InlineData(ThisTier.Owned, ThisTier.ReadonlyRef)]
    public void ASlotWrittenWithATierStillNeedsWhatItsNeediestOwnedFillerNeeds(ThisTier filler, ThisTier needed)
    {
        var look = new Method("Look", f.Void, [], DeclarationFragments.Public) { DeclaringType = rev, DeclaredThisTier = ThisTier.ReadonlyRef };
        rev.MethodsList.Add(look);
        var motor = Class("Motor", new MemberModifiers { IsOwned = true });
        motor.BaseAbstractTypes.Add(rev);
        _ = f.Method(motor, "Look", filler);
        f.Model.Model.Clones = new CloneDerivation([motor, f.Engine]);
        using var entered = FlowGraphs.Enter(f.Model.Model);

        Assert.Equal(needed, new ThisTiers().Required(look));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ADefaultImplementationThatCallsASlotOnThisNeedsNothingFromItsReceiver()
    {
        var motor = Class("Motor", new MemberModifiers { IsOwned = true });
        motor.BaseAbstractTypes.Add(rev);
        _ = f.Method(motor, "Rev", ThisTier.Borrowed);
        var shown = new Method("Show", f.Void, [], DeclarationFragments.Public) { DeclaringType = rev, Body = HandBuiltModel.Block(Run(CallOn(This(rev), slot))) };
        rev.MethodsList.Add(shown);
        f.Model.Model.Clones = new CloneDerivation([motor]);
        using var entered = FlowGraphs.Enter(f.Model.Model);

        Assert.Equal(ThisTier.None, new ThisTiers().Required(shown));
        Assert.Equal(ThisTier.Borrowed, new ThisTiers().Required(slot));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("a readonly field", true)]
    [InlineData("a field that is not readonly", false)]
    [InlineData("a readonly field of a type parameter constrained class", false)]
    [InlineData("a readonly field whose struct filler only reads", false)]
    public void ASlotCallThatMayChangeAStructInPlaceNeedsWritableStorage(string field, bool refused)
    {
        var cell = new StructType("Cell", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsOwned = true },
        };
        cell.BaseAbstractTypes.Add(rev);
        _ = Hold(cell, "E", f.Engine);
        _ = f.Method(cell, "Rev", field.EndsWith("only reads", StringComparison.Ordinal) ? ThisTier.Frozen : ThisTier.Borrowed);
        var runner = Class("Runner", new MemberModifiers { IsOwned = true });
        var t = DeclarationFragments.Parameter(runner, runner.Scope, "T");
        t.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        if(field.Contains("class", StringComparison.Ordinal))
        {
            t.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
        }

        t.ConstraintsList.Add(new TypeConstraint(rev));
        var v = new Field("V", t, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = field.StartsWith("a readonly", StringComparison.Ordinal) }) { DeclaringType = runner };
        runner.FieldsList.Add(v);
        var go = f.Body(runner, "Go", ThisTier.Borrowed, Run(CallOn(Access(This(runner), v, 37), slot)));
        f.Model.Model.Clones = new CloneDerivation([cell, runner, f.Engine]);
        using var entered = FlowGraphs.Enter(f.Model.Model);

        var found = f.Model.Analyze(new SlotBorrowAnalyzer(), go.Body, [cell, runner, f.Engine], owner: runner, member: go);

        Assert.Equal(refused ? ["MIST0262"] : [], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ASlotReachedThroughAClosedAbstractIsJudgedAsItsDefinition()
    {
        var motor = Class("Motor", new MemberModifiers { IsOwned = true });
        motor.BaseAbstractTypes.Add(rev);
        _ = f.Method(motor, "Rev", ThisTier.Borrowed);
        var closed = new Method("Rev", f.Void, [], DeclarationFragments.Public) { DeclaringType = rev, SourceDeclaration = slot };
        f.Model.Model.Clones = new CloneDerivation([motor]);
        using var entered = FlowGraphs.Enter(f.Model.Model);

        Assert.True(SlotFillers.IsSlot(closed));
        Assert.Equal(ThisTier.Borrowed, new ThisTiers().Required(closed));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ADefaultImplementationIsNoSlot()
    {
        var defaulted = new Method("Spin", f.Void, [], DeclarationFragments.Public) { DeclaringType = rev, Body = HandBuiltModel.Block() };

        Assert.False(SlotFillers.IsSlot(defaulted));
        Assert.True(SlotFillers.IsSlot(slot));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(ThisTier.Borrowed, ThisTier.Frozen, true)]
    [InlineData(ThisTier.Borrowed, ThisTier.ReadonlyRef, true)]
    [InlineData(ThisTier.Borrowed, ThisTier.Borrowed, false)]
    [InlineData(ThisTier.Frozen, ThisTier.Frozen, false)]
    [InlineData(ThisTier.Owned, ThisTier.Borrowed, false)]
    public void ACallThroughASlotOnALeaseOfAConstrainedTypeParameterIsJudgedByTheReceiverRule(ThisTier filler, ThisTier lease, bool refused)
    {
        var motor = Class("Motor", new MemberModifiers { IsOwned = true });
        motor.BaseAbstractTypes.Add(rev);
        _ = f.Method(motor, "Rev", filler);
        var host = Class("Program", default);
        var t = DeclarationFragments.Parameter(host, host.Scope, "T");
        t.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        t.ConstraintsList.Add(new TypeConstraint(rev));
        var r = Bound(new Parameter("r", t, new ParameterModifier(IsReadonly: lease == ThisTier.ReadonlyRef, IsRef: lease == ThisTier.ReadonlyRef, lease switch
        {
            ThisTier.Frozen => OwnershipKind.Frozen,
            ThisTier.Borrowed => OwnershipKind.Borrowed,
            _ => OwnershipKind.Unrestricted,
        })));
        var g = new Method("G", f.Void, [r.Parameter!], DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = host,
            Body = HandBuiltModel.Block(Run(CallOn(Ref(r), slot, 37))),
        };
        f.Model.Model.Clones = new CloneDerivation([motor, host]);
        using var entered = FlowGraphs.Enter(f.Model.Model);

        var found = f.Model.Analyze(new TierAnalyzer(), g.Body, owner: host, member: g);

        Assert.Equal(refused ? ["MIST0231"] : [], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(found, diagnostic => Assert.Contains("which may be a 'Motor' whose 'Rev' needs it", diagnostic.Message, StringComparison.Ordinal));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("declared owned", true)]
    [InlineData("inferred owned from handing this to an owned parameter", true)]
    [InlineData("declared borrowed", false)]
    [InlineData("inferred borrowed", false)]
    [InlineData("declared owned on an ordinary type", false)]
    [InlineData("declared owned for a slot with a default body", false)]
    [InlineData("declared owned for a slot .NET declares", false)]
    public void AFillerOfAnOwnedTypeMayLendThisButNeverConsumeIt(string filler, bool refused)
    {
        var abstraction = rev;
        if(filler.EndsWith("default body", StringComparison.Ordinal))
        {
            abstraction = new AbstractType("IRev", "Probe", new Scope(null), null, null);
            abstraction.MethodsList.Add(new Method("Rev", f.Void, [], DeclarationFragments.Public) { DeclaringType = abstraction, Body = HandBuiltModel.Block() });
        }
        else if(filler.EndsWith(".NET declares", StringComparison.Ordinal))
        {
            rev.Modifiers = new MemberModifiers { IsClrProjected = true };
        }

        var tok = Class("Tok", filler.EndsWith("ordinary type", StringComparison.Ordinal) ? default : new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        tok.BaseAbstractTypes.Add(abstraction);
        var burn = Static("Burn", f.Void, Parameter("t", tok, OwnershipKind.Owned));
        var bump = Hold(tok, "N", f.Int32);
        var (tier, statements) = filler switch
        {
            "inferred owned from handing this to an owned parameter" => ((ThisTier?)null, new Statement[] { Run(Call(burn, This(tok))) }),
            "inferred borrowed" => (null, [Run(Assign(Access(This(tok), bump), HandBuiltModel.Literal(f.Int32, 1L)))]),
            "declared borrowed" => (ThisTier.Borrowed, []),
            _ => (ThisTier.Owned, []),
        };
        tok.MethodsList.Add(new Method("Rev", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringType = tok,
            DeclaredThisTier = tier,
            DeclarationNode = DeclarationFragments.At<MethodDeclarationNode>(37),
            Body = HandBuiltModel.Block(statements),
        });
        f.Model.Model.Clones = new CloneDerivation([tok]);
        using var entered = FlowGraphs.Enter(f.Model.Model);

        var found = f.Model.Analyze(new ConformanceAnalyzer(), types: [abstraction, tok]).Where(diagnostic => diagnostic.Number.Value == "MIST0544").ToList();

        Assert.Equal(refused ? 1 : 0, found.Count);
        Assert.All(found, diagnostic => Assert.Contains("'Tok' does not fill slot 'void Rev()' of 'IRev'", diagnostic.Message, StringComparison.Ordinal));
    }
}