using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 11's decisions over types and declarations: what never crosses into .NET, what .NET may
/// not run on or give back, and what a Mist member .NET calls back may not take.
/// </summary>
[Trait("Tier", "1")]
public sealed class ClrBoundaryDecisionTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("a linear value", true)]
    [InlineData("a union holding a linear value", true)]
    [InlineData("a value task", true)]
    [InlineData("a relevant value", true)]
    [InlineData("an affine value", false)]
    [InlineData("an owned value with no discipline", false)]
    [InlineData("a type parameter constrained linear", true)]
    [InlineData("a type parameter constrained relevant", true)]
    [InlineData("a type parameter constrained affine", false)]
    [InlineData("a tuple holding a linear value", true)]
    public void OnlyALinearOrRelevantValueIsAnObligationDotNetWouldDrop(string value, bool obligation)
    {
        var relevant = OwnedSlotFragments.Class("Lease", new MemberModifiers { IsOwned = true, Discipline = SubstructuralDiscipline.Relevant });
        _ = OwnedSlotFragments.Hold(relevant, "Id", f.Int32);
        var type = value switch
        {
            "a linear value" => f.Ticket,
            "a union holding a linear value" => f.Model.Interner.GetOrCreateUnionType([f.Ticket, f.Model.Type("String")]),
            "a value task" => f.Model.Interner.GetOrCreateConstructedType(Task("ValueTask<>", SubstructuralDiscipline.Linear), [f.Int32]),
            "a relevant value" => relevant,
            "an affine value" => f.Pass,
            "a type parameter constrained linear" => Constrained(TypeParameterConstraintKind.Linear),
            "a type parameter constrained relevant" => Constrained(TypeParameterConstraintKind.Relevant),
            "a type parameter constrained affine" => Constrained(TypeParameterConstraintKind.Affine),
            "a tuple holding a linear value" => OwnedSlotFragments.Tuple(f.Int32, f.Ticket),
            _ => f.Engine,
        };

        Assert.Equal(obligation, ClrBoundary.Obligation(type));
    }

    [Theory]
    [InlineData("a .NET method on an owned value", true)]
    [InlineData("a value task's own Drop", false)]
    [InlineData("a .NET method on a copyable value", false)]
    [InlineData("a Mist method on an owned value", false)]
    public void NoDotNetMemberRunsOnAnOwnedValueButAValueTasksDrop(string call, bool refused)
    {
        var valueTask = Task("ValueTask<>", SubstructuralDiscipline.Linear);
        var (member, receiver) = call switch
        {
            "a value task's own Drop" => (new Method("Drop", f.Engine, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = valueTask },
                (IMistType)f.Model.Interner.GetOrCreateConstructedType(valueTask, [f.Engine])),
            "a .NET method on a copyable value" => (Projected("ToString", f.Model.Type("String")), f.Int32),
            "a Mist method on an owned value" => (f.Rev, f.Engine),
            _ => (Projected("ToString", f.Model.Type("String")), f.Engine),
        };

        Assert.Equal(refused, ClrBoundary.ReceiverRefused(member, receiver, f.Clones()));
    }

    [Theory]
    [InlineData("a tuple holding an owned value", true, true)]
    [InlineData("a union of an owned value and a string", true, true)]
    [InlineData("an owned value with no formatter of its own", true, true)]
    [InlineData("an owned value whose own ToString fills no .NET slot", true, true)]
    [InlineData("an owned value whose ToString fills a .NET base's slot and reads it frozen", true, false)]
    [InlineData("an owned value whose ToString fills a .NET base's slot and borrows it", true, true)]
    [InlineData("an IFormattable whose two-argument formatter reads it frozen", true, false)]
    [InlineData("an IFormattable whose two-argument formatter borrows it", true, true)]
    [InlineData("an IFormattable whose two-argument formatter takes it owned", true, true)]
    [InlineData("an optional of an IFormattable whose formatter reads it frozen", true, false)]
    [InlineData("an IFormattable concatenated, which calls its formatter of no arguments", false, true)]
    [InlineData("a copyable value", true, false)]
    public void AnOwnedValueIsFormattedOnlyByAMistFormatterInADotNetSlotThatReadsIt(string hole, bool interpolated, bool refused)
    {
        var motor = OwnedSlotFragments.Class("Motor", new MemberModifiers { IsOwned = true });
        _ = OwnedSlotFragments.Hold(motor, "Rpm", f.Int32);
        var text = f.Model.Type("String");
        var type = hole switch
        {
            "a tuple holding an owned value" => OwnedSlotFragments.Tuple(f.Int32, Formattable(Formatted(motor, 2, ThisTier.Frozen))),
            "a union of an owned value and a string" => f.Model.Interner.GetOrCreateUnionType([Formattable(Formatted(motor, 2, ThisTier.Frozen)), text]),
            "an owned value with no formatter of its own" => f.Engine,
            "an owned value whose own ToString fills no .NET slot" => Formatted(motor, 0, ThisTier.Frozen),
            "an owned value whose ToString fills a .NET base's slot and reads it frozen" => Overriding(ThisTier.Frozen),
            "an owned value whose ToString fills a .NET base's slot and borrows it" => Overriding(ThisTier.Borrowed),
            "an IFormattable whose two-argument formatter borrows it" => Formattable(Formatted(motor, 2, ThisTier.Borrowed)),
            "an IFormattable whose two-argument formatter takes it owned" => Formattable(Formatted(motor, 2, ThisTier.Owned)),
            "an optional of an IFormattable whose formatter reads it frozen" => f.Model.Interner.GetOrCreateUnionType([Formattable(Formatted(motor, 2, ThisTier.Frozen)), f.Void]),
            "a copyable value" => f.Int32,
            _ => Formattable(Formatted(motor, 2, ThisTier.Frozen)),
        };

        Assert.Equal(refused, ClrBoundary.FormatRefused(type, interpolated, f.Clones(), new ThisTiers(), f.Model.Interner));
    }

    [Theory]
    [InlineData("a .NET method returning an owned value", true)]
    [InlineData("a .NET method returning a value task of an owned result", true)]
    [InlineData("a .NET method returning a value task of a copyable result", false)]
    [InlineData("a .NET field of an owned value type", true)]
    [InlineData("a task's own Drop returning an owned result", false)]
    [InlineData("a Mist method returning an owned value", false)]
    [InlineData("a .NET method returning a copyable value", false)]
    [InlineData("a .NET method returning an owned generic type over an owned value", true)]
    [InlineData("a generic .NET method returning an array of owned values", true)]
    [InlineData("a generic .NET method returning a .NET enumerable of owned values", true)]
    [InlineData("a generic .NET method returning an array of copyable values", false)]
    [InlineData("a .NET conversion to an owned value", true)]
    [InlineData("an intrinsic conversion the emitter supplies, to an owned value", false)]
    public void ADotNetResultOfAnOwnedValueTypeIsUnprovenUnlessItIsAFreshTask(string result, bool refused)
    {
        var valueTask = Task("ValueTask<>", SubstructuralDiscipline.Linear);
        var host = HandBuiltModel.Class("Api");
        (object Member, IMistType Type) found = result switch
        {
            "a .NET method returning an owned generic type over an owned value" => Returning(Projected("Shelve", f.Engine), Shelved(f.Engine)),
            "a generic .NET method returning an array of owned values" => Returning(Generic("ToArray"), ArrayOf(f.Engine)),
            "a generic .NET method returning a .NET enumerable of owned values" => Returning(Generic("Repeat"), EnumerableOf(f.Engine)),
            "a generic .NET method returning an array of copyable values" => Returning(Generic("ToArray"), ArrayOf(f.Int32)),
            "a .NET conversion to an owned value" => (Conversion(new MemberModifiers { IsStatic = true, IsClrProjected = true }), f.Engine),
            "an intrinsic conversion the emitter supplies, to an owned value" => (Conversion(new MemberModifiers { IsStatic = true, IsIntrinsic = true }), f.Engine),
            "a .NET method returning a value task of an owned result" => (Projected("FromResult", valueTask), f.Model.Interner.GetOrCreateConstructedType(valueTask, [f.Engine])),
            "a .NET method returning a value task of a copyable result" => (Projected("FromResult", valueTask), f.Model.Interner.GetOrCreateConstructedType(valueTask, [f.Int32])),
            "a .NET field of an owned value type" => (new Field("Kept", f.Engine, OwnershipKind.Unrestricted, new MemberModifiers { IsClrProjected = true }) { DeclaringType = host }, f.Engine),
            "a task's own Drop returning an owned result" => (new Method("Drop", f.Engine, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = Task("Task<>", SubstructuralDiscipline.Relevant) }, f.Engine),
            "a Mist method returning an owned value" => (new Method("Make", f.Engine, [], new MemberModifiers { IsStatic = true }) { DeclaringType = host }, f.Engine),
            "a .NET method returning a copyable value" => (Projected("Count", f.Int32), f.Int32),
            _ => (Projected("Find", f.Engine), f.Engine),
        };

        Assert.Equal(refused, ClrBoundary.ResultRefused(found.Member, found.Type, f.Clones()));
    }

    [Theory]
    [InlineData("a value task of a copyable result", true)]
    [InlineData("an owned value", false)]
    [InlineData("a copyable value", false)]
    public void OnlyAFreshDotNetTaskIsAnOwnedResult(string result, bool owns)
    {
        var valueTask = Task("ValueTask<>", SubstructuralDiscipline.Linear);
        IMistType type = result switch
        {
            "a value task of a copyable result" => f.Model.Interner.GetOrCreateConstructedType(valueTask, [f.Int32]),
            "an owned value" => f.Engine,
            _ => f.Int32,
        };

        Assert.Equal(owns, ClrBoundary.OwnsResult(Projected("Fetch", type), type, f.Clones()));
    }

    [Theory]
    [InlineData("takes this owned", true)]
    [InlineData("takes an owned value owned", true)]
    [InlineData("takes an owned value borrowed ref", true)]
    [InlineData("borrows this beside an owned parameter", true)]
    [InlineData("borrows an owned parameter beside another", true)]
    [InlineData("borrows its one owned value", false)]
    [InlineData("reads this frozen beside a frozen owned parameter", false)]
    [InlineData("takes only copyable values", false)]
    public void ADotNetCallbackTakesNoTierDotNetCannotGive(string filler, bool fault)
    {
        var frozen = new ParameterModifier(false, false, OwnershipKind.Frozen);
        var borrowed = new ParameterModifier(false, false, OwnershipKind.Borrowed);
        var (tier, parameters) = filler switch
        {
            "takes this owned" => (ThisTier.Owned, Array.Empty<Parameter>()),
            "takes an owned value owned" => (ThisTier.ReadonlyRef, [new Parameter("other", f.Engine, new ParameterModifier(false, false, OwnershipKind.Owned))]),
            "takes an owned value borrowed ref" => (ThisTier.ReadonlyRef, [new Parameter("other", f.Engine, new ParameterModifier(false, true, OwnershipKind.Borrowed))]),
            "borrows this beside an owned parameter" => (ThisTier.Borrowed, [new Parameter("other", f.Engine, frozen)]),
            "borrows an owned parameter beside another" => (ThisTier.ReadonlyRef, [new Parameter("left", f.Engine, borrowed), new Parameter("right", f.Engine, frozen)]),
            "borrows its one owned value" => (ThisTier.Borrowed, []),
            "reads this frozen beside a frozen owned parameter" => (ThisTier.Frozen, [new Parameter("other", f.Engine, frozen)]),
            _ => (ThisTier.ReadonlyRef, [new Parameter("n", f.Int32)]),
        };
        var method = new Method("CompareTo", f.Int32, [.. parameters], default) { DeclaringType = f.Engine, DeclaredThisTier = tier };

        Assert.Equal(fault, ClrBoundary.CallbackFault(method, f.Engine, f.Clones(), new ThisTiers()) is not null);
    }

    [Theory]
    [InlineData("a linear value", true)]
    [InlineData("a temporary linear value", true)]
    [InlineData("an owned value with no discipline", false)]
    public void AValueUsedAsADotNetIndexIsMovedThereSoAnObligationCannotBe(string value, bool obligation)
    {
        var type = value is "a linear value" or "a temporary linear value" ? (IMistType)f.Ticket : f.Engine;
        var indexer = new Indexer(f.Int32, [new Parameter("key", HandBuiltModel.Class("Object"))], new MemberModifiers { IsClrProjected = true })
        {
            DeclaringType = HandBuiltModel.Class("Hashtable"),
        };
        var index = new IndexExpression(HandBuiltModel.Node(), OwnedSlotFragments.Ref(OwnedSlotFragments.Local("h", HandBuiltModel.Class("Hashtable"))),
            value == "a temporary linear value" ? OwnedSlotFragments.New(type) : OwnedSlotFragments.Ref(OwnedSlotFragments.Local("t", type)), f.Int32)
        { Indexer = indexer };

        var found = ClrBoundary.Obligations([index], f.Clones()).ToList();

        Assert.Equal(obligation, found.Count == 1);
        Assert.All(found, refused => Assert.Equal(("key", "this[]"), (refused.Parameter, refused.Member)));
    }

    [Theory]
    [InlineData("a frozen lease at a .NET indexer", true)]
    [InlineData("a frozen lease at a Mist indexer", false)]
    [InlineData("a copyable index at a .NET indexer", false)]
    public void ALeaseUsedAsADotNetIndexIsCloned(string use, bool cloned)
    {
        var key = use == "a copyable index at a .NET indexer" ? (IMistType)f.Int32 : f.Engine;
        var indexer = new Indexer(f.Int32, [new Parameter("key", HandBuiltModel.Class("Object"))], new MemberModifiers { IsClrProjected = use != "a frozen lease at a Mist indexer" })
        {
            DeclaringType = HandBuiltModel.Class("Hashtable"),
        };
        f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], DeclarationFragments.Public) { DeclaringType = f.Engine, ReturnOwnership = OwnershipKind.Owned });
        var lease = OwnedSlotFragments.Ref(OwnedSlotFragments.Local("g", key, OwnershipKind.Frozen));

        var given = Assert.Single(OwnedProvenance.AtParameters(f.Clones(), [lease], indexer.ParametersList, indexer));

        Assert.Equal(cloned, given is CloneExpression { Source: var source } && ReferenceEquals(source, lease));
    }

    [Theory]
    [InlineData("a selection of leases of one clonable type", true)]
    [InlineData("a selection of leases of two types", false)]
    [InlineData("a direct lease, which is no selection", false)]
    public void ASelectionOfLeasesHandedToADotNetParameterTypedAboveItsLeavesIsClonedAsItsLeavesAre(string argument, bool cloned)
    {
        var top = HandBuiltModel.Class("Object");
        var add = new Method("Add", f.Void, [new Parameter("value", top)], new MemberModifiers { IsStatic = true, IsClrProjected = true }) { DeclaringType = HandBuiltModel.Class("ArrayList") };
        f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], DeclarationFragments.Public) { DeclaringType = f.Engine, ReturnOwnership = OwnershipKind.Owned });
        var other = OwnedSlotFragments.Class("Gear", new MemberModifiers { IsOwned = true });
        other.MethodsList.Add(new Method("Clone", other, [], DeclarationFragments.Public) { DeclaringType = other, ReturnOwnership = OwnershipKind.Owned });
        var a = OwnedSlotFragments.Ref(OwnedSlotFragments.Local("a", f.Engine, OwnershipKind.Frozen));
        var b = OwnedSlotFragments.Ref(OwnedSlotFragments.Local("b", argument.EndsWith("two types", StringComparison.Ordinal) ? other : f.Engine, OwnershipKind.Frozen));
        Expression given = argument.StartsWith("a direct lease", StringComparison.Ordinal) ? a : new SwitchExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(f.Int32, 0L), [
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), null, a),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), null, b)], top);

        var passed = Assert.Single(OwnedProvenance.AtParameters(new([f.Engine, other]), [given], add.ParametersList, add));

        Assert.Equal(cloned, passed is CloneExpression { Source: SwitchExpression });
    }

    [Theory]
    [InlineData("a linear value to a .NET base constructor", true)]
    [InlineData("an affine value to a .NET base constructor", false)]
    [InlineData("a linear value to a Mist base constructor", false)]
    public void AnObligationPassedToADotNetBaseConstructorIsRefused(string chain, bool obligation)
    {
        var projected = chain.EndsWith(".NET base constructor", StringComparison.Ordinal);
        var target = new Parameter("target", HandBuiltModel.Class("Object"));
        var chained = new Constructor("WeakReference", HandBuiltModel.Class("WeakReference"), [target], new MemberModifiers { IsClrProjected = projected })
        {
            DeclaringType = HandBuiltModel.Class("WeakReference"),
        };
        var type = chain.StartsWith("a linear", StringComparison.Ordinal) ? (IMistType)f.Ticket : f.Pass;
        var constructor = new Constructor("W", HandBuiltModel.Class("W"), [], default) { ChainedConstructor = chained };
        constructor.ChainArgumentsList.Add(OwnedSlotFragments.Ref(OwnedSlotFragments.Local("t", type)));

        var found = ClrBoundary.ChainObligations(constructor, f.Clones()).ToList();

        Assert.Equal(obligation, found.Count == 1);
        Assert.All(found, refused => Assert.Equal("target", refused.Parameter));
    }

    [Theory]
    [InlineData("an IFormattable whose formatter borrows it", true)]
    [InlineData("an optional of an IFormattable whose formatter borrows it", true)]
    [InlineData("an owned value with no formatter of its own", false)]
    public void AMistFormatterIsFoundBehindAnOptional(string hole, bool found)
    {
        var motor = OwnedSlotFragments.Class("Motor", new MemberModifiers { IsOwned = true });
        _ = OwnedSlotFragments.Hold(motor, "Rpm", f.Int32);
        var type = hole switch
        {
            "an IFormattable whose formatter borrows it" => Formattable(Formatted(motor, 2, ThisTier.Borrowed)),
            "an optional of an IFormattable whose formatter borrows it" => f.Model.Interner.GetOrCreateUnionType([Formattable(Formatted(motor, 2, ThisTier.Borrowed)), f.Void]),
            _ => f.Engine,
        };

        Assert.Equal(found, ClrBoundary.MistFormatter(type, interpolated: true, f.Clones(), f.Model.Interner) is { Formatter.Name: "ToString" });
    }

    [Theory]
    [InlineData("a member the refused .NET base declares", true)]
    [InlineData("a member System.Object declares", false)]
    [InlineData("a member of a type whose base is owned", false)]
    public void OnlyAMemberInheritedThroughARefusedBaseIsLeftToTheBaseRefusal(string member, bool inherited)
    {
        var collection = new ClassType("Collection", "System", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsClrProjected = true } };
        var root = new ClassType("Object", "System", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsClrProjected = true } };
        collection.BaseType = root;
        var bag = OwnedSlotFragments.Class("Bag", new MemberModifiers { IsOwned = true });
        bag.BaseType = member == "a member of a type whose base is owned" ? f.Engine : collection;
        var count = new Property("Count", f.Int32, new MemberModifiers { IsClrProjected = true })
        {
            DeclaringType = member == "a member System.Object declares" ? root : member == "a member of a type whose base is owned" ? f.Engine : collection,
        };

        Assert.Equal(inherited, DeclarationTiers.InheritsThroughRefusedBase(bag, count, f.Clones()));
    }

    private static TypeParameter Constrained(TypeParameterConstraintKind kind)
    {
        var host = HandBuiltModel.Class("Pass<>");
        var parameter = DeclarationFragments.Parameter(host, host.Scope, "T");
        parameter.ConstraintsList.Add(new KeywordConstraint(kind));
        return parameter;
    }

    private static (object Member, IMistType Type) Returning(Method method, IMistType result)
    {
        return (method, result);
    }

    private static Method Generic(string name)
    {
        var method = Projected(name, HandBuiltModel.Class("Object"));
        method.TypeParametersList.Add(new TypeParameter("TSource", 0, new Scope(null), null));
        return method;
    }

    private Method Conversion(MemberModifiers modifiers)
    {
        return new CastOperator(f.Engine, new Parameter("value", f.Int32), isImplicit: false, modifiers) { DeclaringType = HandBuiltModel.Class("Id") };
    }

    private IMistType Shelved(IMistType item)
    {
        return f.Model.Interner.GetOrCreateConstructedType(f.Shelf, [item]);
    }

    private IMistType ArrayOf(IMistType element)
    {
        var array = new ClassType("Array<,>", "Standard", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        _ = DeclarationFragments.Parameter(array, array.Scope, "T");
        _ = DeclarationFragments.Parameter(array, array.Scope, "N");
        return new ConstructedType(array, [element, new LiftedType(f.Int32, 3L)]);
    }

    private IMistType EnumerableOf(IMistType element)
    {
        var enumerable = new AbstractType("IEnumerable<>", "System.Collections.Generic", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsClrProjected = true } };
        _ = DeclarationFragments.Parameter(enumerable, enumerable.Scope, "T");
        return f.Model.Interner.GetOrCreateConstructedType(enumerable, [element]);
    }

    private ClassType Overriding(ThisTier tier)
    {
        var shown = new ClassType("Shown", "Clr", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        _ = NativeSlotFragments.Slot(shown, "ToString", NativeSlotKind.Defaulted, f.Model.Type("String"));
        var motor = OwnedSlotFragments.Class("Dial", new MemberModifiers { IsOwned = true });
        motor.BaseType = shown;
        _ = OwnedSlotFragments.Hold(motor, "Rpm", f.Int32);
        motor.MethodsList.Add(new Method("ToString", f.Model.Type("String"), [], DeclarationFragments.Public)
        {
            DeclaringType = motor,
            DeclaredThisTier = tier,
            DeclarationNode = HandBuiltModel.Node(10),
            Scope = new Scope(motor.Scope),
            Body = HandBuiltModel.Block(),
        });
        return motor;
    }

    private ClassType Task(string name, SubstructuralDiscipline discipline)
    {
        var task = f.Model.Type(name);
        task.Modifiers = new MemberModifiers { IsIntrinsic = true, Discipline = discipline };
        return task;
    }

    private static Method Projected(string name, IMistType returns)
    {
        var host = HandBuiltModel.Class("Api");
        return new Method(name, returns, [], new MemberModifiers { IsClrProjected = true }) { DeclaringType = host };
    }

    private ClassType Formatted(ClassType type, int arity, ThisTier tier)
    {
        var parameters = Enumerable.Range(0, arity).Select(i => new Parameter($"p{i}", f.Model.Type("String"))).ToList();
        type.MethodsList.Add(new Method("ToString", f.Model.Type("String"), parameters, default) { DeclaringType = type, DeclaredThisTier = tier, Body = HandBuiltModel.Block() });
        return type;
    }

    private static ClassType Formattable(ClassType type)
    {
        type.BaseAbstractTypes.Add(new AbstractType("IFormattable", "System", new Scope(null), null, null));
        return type;
    }
}