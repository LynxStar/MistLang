using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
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
/// One mistake, one report, over hand-built bodies: a use of a declaration or source another rule already refuses is
/// silent, and the same use of one that is not refused is still judged, so no silence hides an independent mistake.
/// </summary>
[Trait("Tier", "2")]
public sealed class FollowOnSilenceTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("an affine context binding")]
    [InlineData("an owned context binding")]
    public void AContextBindingGivenToAnOwnedParameterIsRefusedAsInstalledAndAsUnowned(string binding)
    {
        var ctx = new LocalVariable("ctx", binding == "an affine context binding" ? f.Pass : f.Engine) { IsContextBound = true, IsClauseBound = true };
        var keep = Static("Keep", f.Void, Declared("p", ctx.Type, OwnershipKind.Owned));
        var body = HandBuiltModel.Block(Run(Call(keep, Ref(ctx, 37))));

        Assert.Equal(["MIST0479", "MIST0264"], f.Model.Analyze(new OwnershipAnalyzer(), body, f.Types).Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData(false, new[] { "MIST0264" })]
    [InlineData(true, new[] { "MIST0264" })]
    public void AMoveThatWouldHaveClonedIsRefusedThoughOnlyARefusedFieldKeepsTheTypeFromCloning(bool alsoUnclonable, string[] expected)
    {
        var res = Class("Res", new MemberModifiers { IsOwned = true });
        _ = Hold(res, "V", f.Int32);
        _ = Hold(res, "F", f.Model.Interner.GetOrCreateFunctionType([], f.Int32));
        var sub = Class("Sub", new MemberModifiers { IsOwned = true });
        sub.BaseType = res;
        if(alsoUnclonable)
        {
            sub.MethodsList.Add(new Method("Clone", sub, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = sub });
        }

        var ctx = new LocalVariable("ctx", res) { Ownership = OwnershipKind.Frozen };
        var keep = Static("Keep", f.Void, Declared("p", res, OwnershipKind.Owned));
        var body = HandBuiltModel.Block(Run(Call(keep, Ref(ctx, 37))));

        var found = f.Model.Analyze(new OwnershipAnalyzer(), body, [.. f.Types, res, sub]);
        Assert.Equal(expected, found.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(found, diagnostic =>
        {
            Assert.Equal(alsoUnclonable, diagnostic.Message.Contains("its subclass 'Sub' declares a 'Clone()'", StringComparison.Ordinal));
            Assert.DoesNotContain("field 'F'", diagnostic.Message, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData(false, ThisTier.Owned)]
    [InlineData(true, ThisTier.Owned)]
    public void AThisKeptFromCloningByARefusedFieldIsTakenOwnedByItsHandOff(bool alsoUnclonable, ThisTier needed)
    {
        var res = Class("Res", new MemberModifiers { IsOwned = true });
        _ = Hold(res, "F", f.Model.Interner.GetOrCreateFunctionType([], f.Int32));
        var sub = Class("Sub", new MemberModifiers { IsOwned = true });
        sub.BaseType = res;
        if(alsoUnclonable)
        {
            sub.MethodsList.Add(new Method("Clone", sub, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = sub });
        }

        var keep = Static("Keep", f.Void, Declared("p", res, OwnershipKind.Owned));
        var give = f.Body(res, "Give", null, Run(Call(keep, This(res))));
        f.Model.Model.Clones = new CloneDerivation([.. f.Types, res, sub]);
        using var entered = FlowGraphs.Enter(f.Model.Model);

        Assert.Equal(needed, new ThisTiers().Inferred(give));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AConversionResultNotDeclaredOwnedIsRefusedIntoAnOwnedParameter(bool declared)
    {
        var make = new CastOperator(f.Engine, Declared("n", f.Int32, OwnershipKind.Unrestricted), isImplicit: false, DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = f.Engine,
            DeclarationNode = declared ? HandBuiltModel.Node(30) : null,
        };
        var keep = Static("Keep", f.Void, Declared("p", f.Engine, OwnershipKind.Owned));
        var cast = new CastExpression(HandBuiltModel.Node(37), HandBuiltModel.Literal(f.Int32, 1L), f.Engine, [new ConversionFunction(make, f.Int32, f.Engine)], f.Engine);
        var body = HandBuiltModel.Block(Run(Call(keep, cast)));

        Assert.Contains(f.Model.Analyze(new OwnershipAnalyzer(), body, f.Types), found => found.Number.Value == "MIST0264");
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void ALeaseReturnedFromAResultTheDeclarationRefusesDoesNotEscape(bool declared, bool reported)
    {
        var e = Bound(Declared("e", f.Engine, OwnershipKind.Borrowed));
        var get = new Method("Get", f.Engine, [e.Parameter!], DeclarationFragments.Public with { IsStatic = true })
        {
            ReturnOwnership = OwnershipKind.Borrowed,
            DeclarationNode = declared ? HandBuiltModel.Node(30) : null,
            Body = DeclarationFragments.Returning(Ref(e, 37)),
        };

        Assert.Equal(reported, f.Model.Analyze(new OwnershipAnalyzer(), get.Body, f.Types, member: get).Any(found => found.Number.Value == "MIST0508"));
    }

    [Theory]
    [InlineData("a .NET class", false, true)]
    [InlineData("a .NET class", true, true)]
    [InlineData("an owned type", false, true)]
    [InlineData("an owned type", true, true)]
    public void AStoreIntoAFieldWhoseTypeTheDeclarationRefusesIsStillAnOwnedDestination(string held, bool bare, bool reported)
    {
        var type = held == "a .NET class" ? new ClassType("List", "System.Collections", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsClrProjected = true } } : (IMistType)f.Engine;
        var spare = Hold(f.Engine, "Spare", type);
        var c = Bound(Declared("c", type, held == "a .NET class" ? OwnershipKind.Unrestricted : OwnershipKind.Frozen));
        var build = new Constructor("Engine", f.Engine, [c.Parameter!], DeclarationFragments.Public) { DeclaringType = f.Engine };
        Expression target = bare ? Read(spare) : Access(This(f.Engine), spare);
        var body = HandBuiltModel.Block(Run(Assign(target, Ref(c, 37))));

        Assert.Equal(reported, f.Model.Analyze(new OwnershipAnalyzer(), body, f.Types, f.Engine, build).Any(found => found.Number.Value == "MIST0264"));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ReturningThisAsAnAbstractTypeIsAHandOutWhetherOrNotItImplementsIt(bool implements, bool reported)
    {
        var shape = new AbstractType("IShape", "Probe", new Scope(null), null, null);
        if(implements)
        {
            f.Engine.BaseAbstractTypes.Add(shape);
        }

        var view = new Method("View", shape, [], DeclarationFragments.Public)
        {
            DeclaringType = f.Engine,
            Body = HandBuiltModel.Block(new ReturnStatement(This(f.Engine), shape)),
        };

        Assert.Equal(reported, f.Model.Analyze(new HandOutAnalyzer(), view.Body, f.Types, f.Engine, view).Any(found => found.Number.Value == "MIST0486"));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void ADotNetMemberCalledOnAnOwnedReceiverIsReportedInsideAClosureToo(bool inClosure, bool reported)
    {
        var hash = new Method("GetHashCode", f.Int32, [], new MemberModifiers { IsClrProjected = true }) { DeclaringType = HandBuiltModel.Class("Object") };
        var call = CallOn(This(f.Engine), hash, 37);
        Statement use = inClosure
            ? Run(new LambdaExpression(HandBuiltModel.Node(30), [], null, HandBuiltModel.Block(Run(call)), false, f.Model.Interner.GetOrCreateFunctionType([], f.Void, false)))
            : Run(call);
        var look = new Method("Look", f.Void, [], DeclarationFragments.Public) { DeclaringType = f.Engine, Body = HandBuiltModel.Block(use) };

        Assert.Equal(reported, f.Model.Analyze(new ClrBoundaryAnalyzer(), look.Body, f.Types, f.Engine, look).Any(found => found.Number.Value == "MIST0596"));
    }

    [Theory]
    [InlineData(ThisTier.Frozen, null)]
    [InlineData(ThisTier.Borrowed, "MIST0231")]
    [InlineData(ThisTier.Owned, "MIST0231")]
    public void AnInterpolationLendsItsValueFrozenToAMistFormatterWhetherOrNotTheDeclarationIsRefused(ThisTier tier, string? number)
    {
        var motor = Class("Motor", new MemberModifiers { IsOwned = true });
        _ = Hold(motor, "Rpm", f.Int32);
        var text = f.Model.Type("String");
        motor.MethodsList.Add(new Method("ToString", text, [new Parameter("format", text), new Parameter("provider", text)], default)
        {
            DeclaringType = motor,
            DeclaredThisTier = tier,
            Body = HandBuiltModel.Block(),
        });
        motor.BaseAbstractTypes.Add(new AbstractType("IFormattable", "System", new Scope(null), null, null));
        var m = Local("m", motor, OwnershipKind.Owned);
        var body = HandBuiltModel.Block(Declare(m, New(motor)), Run(new InterpolatedStringExpression(HandBuiltModel.Node(), [new InterpolatedStringHole(Ref(m, 37))], text)));

        var found = f.Model.Analyze(new ClrBoundaryAnalyzer(), body).Where(diagnostic => diagnostic.Location is SourceRange { Offset: 37 }).ToList();

        Assert.Equal(number, found.SingleOrDefault()?.Number.Value);
        Assert.All(found, refused => Assert.EndsWith("an interpolation, which lends 'm' to .NET formatting, provides frozen access.", refused.Message, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(OwnershipKind.Unrestricted)]
    [InlineData(OwnershipKind.Frozen)]
    public void ALocationLentByAParameterTheDeclarationRefusesIsStillJudgedAsASlot(OwnershipKind written)
    {
        var e = Bound(Declared("e", f.Engine, written));
        var swap = Static("Swap", f.Void, Declared("s", f.Engine, OwnershipKind.Borrowed, isRef: true));
        var lend = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), swap), [Ref(e, 37)], f.Void, swap, [f.Engine])
        {
            WrittenRef = [true],
        };

        Assert.Equal("MIST0576", Assert.Single(f.Model.Analyze(new SlotBorrowAnalyzer(), HandBuiltModel.Block(Run(lend)))).Number.Value);
    }

    [Theory]
    [InlineData("an untiered indexer parameter", true)]
    [InlineData("a frozen indexer parameter", true)]
    [InlineData("a frozen method parameter", true)]
    public void AnIndexerParameterOfAnOwnedValueIsJudgedInTheBodyAsAMethodParameterIs(string parameter, bool reported)
    {
        var k = Declared("k", f.Engine, parameter == "an untiered indexer parameter" ? OwnershipKind.Unrestricted : OwnershipKind.Frozen);
        k.OfIndexer = parameter != "a frozen method parameter";
        var getter = HandBuiltModel.Block(Run(CallOn(Ref(Bound(k), 37), f.Rev)));

        Assert.Equal(reported, Diagnose(getter).Any(found => found.Number.Value == "MIST0231"));
    }

    [Theory]
    [InlineData(null, OwnershipKind.Owned, false)]
    [InlineData(ThisTier.Borrowed, OwnershipKind.Frozen, true)]
    public void AMemberWhoseWithRefClauseIsRefusedRecordsNoTierSoItsCallsAreJudgedByItsBody(ThisTier? declared, OwnershipKind receiver, bool reported)
    {
        var box = Class("Box", new MemberModifiers { IsOwned = true });
        var n = Hold(box, "N", f.Int32);
        var get = new Method("Get", f.Int32, [], DeclarationFragments.Public)
        {
            DeclaringType = box,
            DeclaredThisTier = declared,
            Body = DeclarationFragments.Returning(Access(This(box), n)),
        };
        box.MethodsList.Add(get);
        var b = Bound(Declared("b", box, receiver));
        var body = HandBuiltModel.Block(Run(CallOn(Ref(b, 37), get)));

        Assert.Equal(reported, Diagnose(body).Any(found => found.Number.Value == "MIST0231"));
    }

    [Fact]
    public void AnOwnedValueStoredInALeaseFieldIsRefusedOnlyAtTheField()
    {
        var car = Class("Car", new MemberModifiers { IsOwned = true });
        var main = new Field("Main", f.Engine, OwnershipKind.Borrowed, DeclarationFragments.Public) { DeclaringType = car, DeclarationNode = HandBuiltModel.Node(30) };
        car.FieldsList.Add(main);
        var e = Bound(Declared("e", f.Engine, OwnershipKind.Owned));
        var build = new Constructor("Car", car, [e.Parameter!], DeclarationFragments.Public)
        {
            DeclaringType = car,
            Body = HandBuiltModel.Block(Run(Assign(Access(This(car), main), Ref(e, 37))), Run(CallOn(Access(This(car), main), f.Rev))),
        };
        car.ConstructorsList.Add(build);

        var found = Assert.Single([.. f.Model.Analyze(new DeclarationTierAnalyzer(), types: [car]), .. Diagnose(build.Body, build, car), .. f.Model.Analyze(new EscapeAnalyzer(), build.Body, owner: car, member: build)]);

        Assert.Equal("MIST0558", found.Number.Value);
    }

    [Fact]
    public void ALambdaGivingAnOwnedValueIsRefusedOnlyAtItsInstantiation()
    {
        var g = Local("g", f.Model.Interner.GetOrCreateFunctionType([], f.Engine, false), infers: true);
        var lambda = new LambdaExpression(HandBuiltModel.Node(37), [], New(f.Engine), null, false, g.Type);
        var body = HandBuiltModel.Block(Declare(g, lambda));

        var found = Assert.Single([.. f.Model.Analyze(new OwnedTypeArgumentAnalyzer(), body), .. Diagnose(body), .. f.Model.Analyze(new EscapeAnalyzer(), body), .. f.Model.Analyze(new HandOutAnalyzer(), body)]);

        Assert.Equal("MIST0538", found.Number.Value);
    }

    [Fact]
    public void AStoreIntoAPropertyOfAnOwnedTypeIsRefusedOnlyAtTheProperty()
    {
        var spare = new Property("Spare", f.Engine, DeclarationFragments.Public) { DeclaringType = f.Rig, DeclarationNode = HandBuiltModel.Node(30), Setter = new PropertyAccessor() };
        f.Rig.PropertiesList.Add(spare);
        var rig = Local("rig", f.Rig, OwnershipKind.Owned);
        var e = Local("e", f.Engine, OwnershipKind.Owned);
        var slot = new MemberAccessExpression(HandBuiltModel.Node(37), Ref(rig), "Spare", f.Engine, member: new PropertyResult(spare, f.Rig, []));
        var body = HandBuiltModel.Block(Declare(rig, New(f.Rig)), Declare(e, New(f.Engine)), Run(Assign(slot, Ref(e))), Run(CallOn(slot, f.Rev)));

        var found = Assert.Single([.. f.Model.Analyze(new DeclarationTierAnalyzer(), types: [f.Rig]), .. Diagnose(body), .. f.Model.Analyze(new HandOutAnalyzer(), body)]);

        Assert.Equal("MIST0557", found.Number.Value);
    }

    [Theory]
    [InlineData(true, "MIST0231 MIST0597")]
    [InlineData(false, "MIST0231")]
    public void ALoopVariableOverADotNetEnumeratorOfOwnedValuesIsRefusedAtTheLoopAndJudgedAtItsUses(bool projected, string numbers)
    {
        var modifiers = new MemberModifiers { IsClrProjected = projected };
        var bag = new ClassType("Bag", "System.Collections", new Scope(null), null, null) { Modifiers = modifiers };
        var current = new Property("Current", f.Engine, modifiers) { DeclaringType = bag };
        var items = Bound(Declared("items", bag, OwnershipKind.Unrestricted));
        var x = Local("x", f.Engine, OwnershipKind.Frozen);
        var loop = new ForEachStatement(x, Ref(items, 30), HandBuiltModel.Block(Run(CallOn(Ref(x), f.Rev, 37))))
        {
            GetEnumerator = new Method("GetEnumerator", bag, [], modifiers) { DeclaringType = bag },
            Current = current,
        };
        var body = HandBuiltModel.Block(loop);

        IEnumerable<Diagnostic> found = [.. Diagnose(body), .. f.Model.Analyze(new ClrBoundaryAnalyzer(), body)];
        Assert.Equal(numbers.Split(' '), found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("an owned class over a relevant base", false)]
    [InlineData("a linear class over a relevant base", true)]
    [InlineData("an owned class over an ordinary base", true)]
    public void ARelevantBaseOfAnOwnedClassIsLeftToTheDropObligationRule(string chain, bool reported)
    {
        var parent = Class("Base", new MemberModifiers { Discipline = chain.EndsWith("relevant base", StringComparison.Ordinal) ? SubstructuralDiscipline.Relevant : SubstructuralDiscipline.None });
        var child = Class("Top", chain.StartsWith("a linear", StringComparison.Ordinal) ? new MemberModifiers { Discipline = SubstructuralDiscipline.Linear } : new MemberModifiers { IsOwned = true });
        child.BaseType = parent;

        Assert.Equal(reported, f.Model.Analyze(new DeclarationTierAnalyzer(), types: [parent, child]).Any(found => found.Number.Value == "MIST0553"));
    }

    [Theory]
    [InlineData(true, "It cannot be exchanged where it is read-only")]
    [InlineData(false, "Take its value with ':='")]
    public void AMoveOutOfAReadonlyFieldAdvisesNoExchange(bool isReadonly, string advice)
    {
        var main = new Field("Main", f.Engine, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = isReadonly }) { DeclaringType = f.Rig };
        f.Rig.FieldsList.Add(main);
        var r = Bound(Declared("r", f.Rig, OwnershipKind.Borrowed));
        var keep = Static("Keep", f.Void, Declared("e", f.Engine, OwnershipKind.Owned));
        var body = HandBuiltModel.Block(Run(Call(keep, Access(Ref(r), main, 37))));

        Assert.Contains(advice, Assert.Single(f.Model.Analyze(new SlotMoveAnalyzer(), body, f.Types)).Message, StringComparison.Ordinal);
    }

    private IReadOnlyList<Diagnostic> Diagnose(Block body, object? member = null, MistType? owner = null)
    {
        return [.. f.Model.Analyze(new OwnershipAnalyzer(), body, f.Types, owner, member), .. f.Model.Analyze(new TierAnalyzer(), body, f.Types, owner, member),
            .. f.Model.Analyze(new TierInferenceAnalyzer(), body, f.Types, owner, member)];
    }

    private static Parameter Declared(string name, IMistType type, OwnershipKind ownership, bool isRef = false)
    {
        return new Parameter(name, type, new ParameterModifier(false, isRef, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(37) };
    }
}