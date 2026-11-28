// Where an owned destination already gets a value nothing else holds, and where the binder has to clone.
// A conversion running a Clone body (newtypes spec Requirement 10.1) IS that clone, so cloning its result
// again runs a second Clone and allocates twice; a newtype's field-by-field copy shares the operand's
// fields and still needs one.

using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class OwnedProvenanceTests
{
    private static readonly CloneDerivation NoClones = new([]);

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("clone-through")]
    [InlineData("declared-owned")]
    public void AConversionThatHandsOverAnOwnedValue_IsNotClonedAgainAtAnOwnedDestination(string conversion)
    {
        var types = new Types();
        var cast = types.Cast(conversion);

        Assert.Same(cast, OwnedProvenance.At(NoClones, OwnershipKind.Owned, cast));
        Assert.Same(cast, Assert.Single(OwnedProvenance.AtParameters(NoClones, [cast], [new Parameter("taken", cast.Type, new ParameterModifier(false, false, OwnershipKind.Owned))], callee: null)));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("copy")]
    public void AConversionThatHandsOverNoOwnedValue_IsClonedOnceAtAnOwnedDestination(string conversion)
    {
        var types = new Types();
        var cast = types.Cast(conversion);

        Assert.Same(cast, Assert.IsType<CloneExpression>(OwnedProvenance.At(NoClones, OwnershipKind.Owned, cast)).Source);
        Assert.Same(cast, OwnedProvenance.At(NoClones, OwnershipKind.Unrestricted, cast));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnImplicitConversionDeclaringAnOwnedResult_IsOwnedProvenanceAsACastOfItIs()
    {
        var types = new Types();
        var called = types.Declared(owned: true);
        var conversion = new ImplicitConversionExpression(HandBuiltModel.Node(), types.Operand(called.SourceParameter.Type), called.TargetType,
            [new ConversionFunction(called, called.SourceParameter.Type, called.TargetType)]);

        Assert.Same(conversion, OwnedProvenance.At(NoClones, OwnershipKind.Owned, conversion));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AFieldReadIntoAnOwnedDestinationIsNeverCopiedButALeaseIs()
    {
        var gear = HandBuiltModel.OwnedClass("Gear");
        gear.MethodsList.Add(new Method("Clone", gear, [], new MemberModifiers { IsOwned = true }) { DeclaringType = gear });
        var holder = HandBuiltModel.OwnedClass("Holder");
        var field = new Field("Main", gear, OwnershipKind.Unrestricted, default) { DeclaringType = holder };
        var read = new MemberAccessExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), holder), "Main", gear, member: new FieldResult(field, holder, []));
        var lease = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("g", gear) { Ownership = OwnershipKind.Borrowed });

        Assert.Same(read, OwnedProvenance.At(NoClones, OwnershipKind.Owned, read));
        Assert.Same(lease, Assert.IsType<CloneExpression>(OwnedProvenance.At(NoClones, OwnershipKind.Owned, lease)).Source);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ALeaseStoredIntoThisWholeIsClonedOnlyWhereItsTypeIsClonable(bool clonable, bool cloned)
    {
        var pack = CloneFragments.Struct("Pack");
        pack.Modifiers = CloneFragments.Public with { IsOwned = clonable, Discipline = clonable ? SubstructuralDiscipline.None : SubstructuralDiscipline.Linear };
        _ = CloneFragments.Field(pack, "Gear", CloneFragments.Class("Gear", owned: true));
        if(clonable)
        {
            pack.MethodsList.Add(new Method("Clone", pack, [], CloneFragments.Public with { IsOwned = true }) { DeclaringType = pack });
        }

        var lease = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("b", pack) { Ownership = OwnershipKind.Borrowed });

        var bound = OwnedProvenance.At(NoClones, OwnedProvenance.StoreTier(new ThisExpression(HandBuiltModel.Node(), pack), lease, NoClones), lease);

        Assert.Equal(cloned, bound is CloneExpression);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("a field as a coalesce operand", false)]
    [InlineData("a field as a switch arm", false)]
    [InlineData("a borrowed ref parameter", false)]
    [InlineData("a borrowed ref parameter as a coalesce operand", false)]
    [InlineData("a borrowed lease as a coalesce operand", true)]
    [InlineData("a field through a frozen view as a switch arm", true)]
    public void AnOwningSlotIsNeverCopiedThroughASelectionButALeaseIs(string source, bool cloned)
    {
        var slots = new Selections();

        var bound = OwnedProvenance.At(NoClones, OwnershipKind.Owned, slots.Value(source));

        Assert.Equal(cloned, Clones(bound));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("a field through a frozen this", true)]
    [InlineData("a field through a frozen this as a coalesce operand", true)]
    [InlineData("a field through a readonly ref this as a switch arm", true)]
    [InlineData("a field through a borrowed this", false)]
    [InlineData("a field through a borrowed this as a coalesce operand", false)]
    public void AFieldOfThisIsALeaseOnlyInAMemberThatDeclaresAReadingThis(string source, bool cloned)
    {
        var slots = new Selections();

        var bound = OwnedProvenance.At(NoClones, OwnershipKind.Owned, slots.Value(source));

        Assert.Equal(cloned, Clones(bound));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ASelectionOfALocalWhoseTierIsInferredLeavesItsCloneToInference(bool inferred, bool pending)
    {
        var slots = new Selections();
        var local = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("me", slots.Gear) { InfersOwnership = inferred, Ownership = inferred ? OwnershipKind.Unrestricted : OwnershipKind.Frozen });

        var bound = OwnedProvenance.At(NoClones, OwnershipKind.Owned, slots.Choice(local));

        Assert.Equal(pending, Assert.IsType<CloneExpression>(bound).IsPending);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ABorrowedRefParameterCopiedIntoAnInferredLocalLeavesTheChoiceToInference(bool inferred, bool cloned)
    {
        var slots = new Selections();
        var into = new LocalVariable("x", slots.Gear) { InfersOwnership = inferred };

        var bound = OwnedProvenance.At(NoClones, OwnershipKind.Unrestricted, slots.Value("a borrowed ref parameter"), into: into);

        Assert.Equal(cloned, bound is CloneExpression { PendingInto: not null });
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void ACopyableStructIsNeverClonedAtAnOwnedDestinationAndAnOwnedValueStructIs(bool holdsAClass, bool cloned)
    {
        var position = MistStruct("Position");
        position.MethodsList.Add(new Method("Clone", position, [], new MemberModifiers { IsOwned = true }) { DeclaringType = position });
        if(holdsAClass)
        {
            position.FieldsList.Add(new Field("Part", HandBuiltModel.OwnedClass("Gear"), OwnershipKind.Unrestricted, default) { DeclaringType = position });
        }

        var lease = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("p", position) { Ownership = OwnershipKind.Frozen });

        Assert.Equal(cloned, OwnedProvenance.At(NoClones, OwnershipKind.Owned, lease) is CloneExpression);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("two constructions", false)]
    [InlineData("an owned local and a construction", false)]
    [InlineData("a borrowed lease and a construction", true)]
    public void ASelectionOfValuesThatAreEachOwnedMovesAndOneWithALeaseIsCloned(string source, bool cloned)
    {
        var slots = new Selections();

        var bound = OwnedProvenance.At(NoClones, OwnershipKind.Owned, slots.Choice(source));

        Assert.Equal(cloned, Clones(bound));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("an optional lease and a construction", "lifted fresh")]
    [InlineData("a lease and a construction", "clone fresh")]
    [InlineData("an owned local and a lease", "owned clone")]
    [InlineData("a nested selection", "clone fresh fresh")]
    [InlineData("a chain of optional leases and a construction", "lifted lifted fresh")]
    [InlineData("a field and a construction", "slot fresh")]
    [InlineData("an optional lease of a type with no Clone and a construction", "lease fresh")]
    [InlineData("two leases", "whole")]
    [InlineData("two constructions", "fresh fresh")]
    public void ASelectionThatMayYieldAnOwnedValueClonesOnlyItsLeaseLeaves(string source, string leaves)
    {
        var slots = new Selections();
        var value = slots.Mixed(source);

        var bound = OwnedProvenance.At(NoClones, OwnershipKind.Owned, value);

        Assert.Equal(leaves, Leaves(bound));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AStructsFieldCopyAndAFieldReachedThroughAViewAreCopiesAtAnOwnedDestination()
    {
        var gear = HandBuiltModel.OwnedClass("Gear");
        gear.MethodsList.Add(new Method("Clone", gear, [], new MemberModifiers { IsOwned = true }) { DeclaringType = gear });
        var position = MistStruct("Position");
        position.MethodsList.Add(new Method("Clone", position, [], new MemberModifiers { IsOwned = true }) { DeclaringType = position });
        position.FieldsList.Add(new Field("Part", gear, OwnershipKind.Unrestricted, default) { DeclaringType = position });
        var holder = HandBuiltModel.OwnedClass("Holder");
        var main = new Field("Main", gear, OwnershipKind.Unrestricted, default) { DeclaringType = holder };
        var at = new Field("At", position, OwnershipKind.Unrestricted, default) { DeclaringType = holder };
        var self = new ThisExpression(HandBuiltModel.Node(), holder);
        var copied = new MemberAccessExpression(HandBuiltModel.Node(), self, "At", position, member: new FieldResult(at, holder, []));
        var frozen = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("c", holder) { Ownership = OwnershipKind.Frozen });
        var viewed = new MemberAccessExpression(HandBuiltModel.Node(), frozen, "Main", gear, member: new FieldResult(main, holder, []));

        Assert.Same(copied, Assert.IsType<CloneExpression>(OwnedProvenance.At(NoClones, OwnershipKind.Owned, copied)).Source);
        Assert.Same(viewed, Assert.IsType<CloneExpression>(OwnedProvenance.At(NoClones, OwnershipKind.Owned, viewed)).Source);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AStoreThroughARefLocalOfAnOwnedValueIsAStoreIntoTheOwnedSlotItAliases()
    {
        var gear = HandBuiltModel.OwnedClass("Gear");
        var alias = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("r", gear) { IsRef = true });
        var view = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("v", gear) { IsRef = true, IsReadonly = true });

        Assert.Equal(OwnershipKind.Owned, OwnedProvenance.OwnershipOf(alias, NoClones));
        Assert.Equal(OwnershipKind.Unrestricted, OwnedProvenance.OwnershipOf(view, NoClones));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("clone-through", null)]
    [InlineData("declared-owned", null)]
    [InlineData("copy", "MIST0264")]
    public void AnOwnedBindingInitializedByAConversion_YieldsOwnershipExactlyWhereTheBinderLeftItUncloned(string conversion, string? expected)
    {
        var types = new Types();
        var cast = types.Cast(conversion);
        var copy = new LocalVariable("copy", cast.Type) { Ownership = OwnershipKind.Owned };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(copy, cast), new ReturnStatement(null, null));
        var probe = HandBuiltModel.Class("Probe");
        var run = new Method("Run", types.Model.Type("Void"), [types.Source!.Parameter!], default) { DeclaringType = probe, Body = body };
        probe.MethodsList.Add(run);

        var findings = types.Model.Analyze(new OwnershipAnalyzer(), body, [], probe, run);

        Assert.Equal(expected, findings.SingleOrDefault()?.Number.Value);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(OwnershipKind.Borrowed, false, true)]
    [InlineData(OwnershipKind.Frozen, false, true)]
    [InlineData(OwnershipKind.Unrestricted, true, true)]
    [InlineData(OwnershipKind.Owned, false, false)]
    public void ALeaseOfAnOwnedValueBoundToAnOwnedDestination_IsCloned(OwnershipKind tier, bool readonlyRef, bool cloned)
    {
        var source = new LocalReferenceExpression(HandBuiltModel.Node(), Lease(tier, readonlyRef));

        Assert.Equal(cloned, OwnedProvenance.At(NoClones, OwnershipKind.Owned, source) is CloneExpression);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(OwnershipKind.Borrowed, false)]
    [InlineData(OwnershipKind.Frozen, false)]
    [InlineData(OwnershipKind.Unrestricted, true)]
    public void ALeaseOfAnOwnedValueClonedIntoAnOwnedBinding_IsNotAMove(OwnershipKind tier, bool readonlyRef)
    {
        var lease = Lease(tier, readonlyRef);
        var model = new HandBuiltModel();
        var copy = new LocalVariable("copy", lease.Type) { Ownership = OwnershipKind.Owned };
        var bound = OwnedProvenance.At(NoClones, OwnershipKind.Owned, new LocalReferenceExpression(HandBuiltModel.Node(), lease));
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(copy, bound), new ReturnStatement(null, null));
        var probe = HandBuiltModel.Class("Probe");
        var run = new Method("Run", model.Type("Void"), [lease.Parameter!], default) { DeclaringType = probe, Body = body };
        probe.MethodsList.Add(run);

        Assert.Empty(model.Analyze(new OwnershipAnalyzer(), body, [], probe, run));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("this", true)]
    [InlineData("an extension receiver", true)]
    [InlineData("an ordinary local", false)]
    public void ACloneOfThisOrOfTheReceiverIsLeftForTheMembersTierToDecide(string source, bool pending)
    {
        var f = new OwnedSlotFragments();
        f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], new MemberModifiers { IsOwned = true }) { DeclaringType = f.Engine });
        Expression value = source switch
        {
            "this" => new ThisExpression(HandBuiltModel.Node(), f.Engine),
            "an extension receiver" => new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("self", f.Engine) { IsReceiver = true }),
            _ => new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("e", f.Engine)),
        };

        var clone = Assert.IsType<CloneExpression>(OwnedProvenance.At(f.Clones(), OwnershipKind.Owned, value));

        Assert.Same(value, clone.Source);
        Assert.Equal(pending, clone.PendingSelf);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("a tuple literal", false)]
    [InlineData("a spread read of an owned local", false)]
    [InlineData("a spread read of a borrowed local", true)]
    public void AnOwnedTupleElementIsClonedOnlyFromALease(string source, bool cloned)
    {
        var engine = Lease(OwnershipKind.Owned, readonlyRef: false).Type;
        var pair = new TupleType([engine, engine]);
        var holder = new LocalVariable("pair", pair) { Ownership = source == "a spread read of an owned local" ? OwnershipKind.Owned : OwnershipKind.Borrowed };
        Expression value = source == "a tuple literal"
            ? new TupleLiteralExpression(HandBuiltModel.Node(), [new NewExpression(HandBuiltModel.Node(), engine, [], null, [], []), new NewExpression(HandBuiltModel.Node(), engine, [], null, [], [])], [null, null], pair)
            : new MemberAccessExpression(HandBuiltModel.Node(90), new LocalReferenceExpression(HandBuiltModel.Node(), holder), "Item1", engine);

        var bound = OwnedProvenance.At(NoClones, OwnershipKind.Owned, value);

        Assert.Equal(cloned, bound is CloneExpression);
        Assert.True(cloned || ReferenceEquals(bound, value));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("a projected method's object parameter", true)]
    [InlineData("a projected method's trailing params element", true)]
    [InlineData("a Mist method's unrestricted parameter", false)]
    public void ALeaseIsClonedAtADotNetParameterSinceItIsMovedThere(string parameter, bool cloned)
    {
        var f = new OwnedSlotFragments();
        f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], new MemberModifiers { IsOwned = true }) { DeclaringType = f.Engine });
        var value = new Parameter("value", f.Model.Type("Object"));
        var callee = new Method("WriteLine", f.Void, [value], new MemberModifiers { IsStatic = true, IsClrProjected = !parameter.StartsWith("a Mist", StringComparison.Ordinal) })
        {
            DeclaringType = HandBuiltModel.Class("Console"),
        };
        var lease = new LocalVariable("b", f.Engine) { Ownership = OwnershipKind.Borrowed, Parameter = new Parameter("b", f.Engine, new ParameterModifier(false, false, OwnershipKind.Borrowed)) };
        var b = new LocalReferenceExpression(HandBuiltModel.Node(), lease);
        IReadOnlyList<Expression> arguments = parameter == "a projected method's trailing params element" ? [HandBuiltModel.Literal(f.Int32, 1), b] : [b];
        IReadOnlyList<Parameter> parameters = parameter == "a projected method's trailing params element"
            ? [new Parameter("format", f.Int32), new Parameter("values", f.Model.Type("Object")) { IsFlattened = true }]
            : [value];

        var bound = OwnedProvenance.AtParameters(f.Clones(), arguments, parameters, callee)[^1];

        Assert.Equal(cloned, bound is CloneExpression { Source: var source } && ReferenceEquals(source, b));
        Assert.True(cloned || ReferenceEquals(bound, b));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("a projected property", "an owned value", OwnershipKind.Owned)]
    [InlineData("a projected indexer", "an owned value", OwnershipKind.Owned)]
    [InlineData("a projected property", "a copyable value", OwnershipKind.Unrestricted)]
    [InlineData("a Mist property", "an owned value", OwnershipKind.Unrestricted)]
    public void AStoreIntoADotNetSetterTakesAnOwnedValueOwned(string target, string value, OwnershipKind expected)
    {
        var f = new OwnedSlotFragments();
        var api = HandBuiltModel.Class("Api");
        var projected = target != "a Mist property";
        var property = new Property("Value", f.Model.Type("Object"), new MemberModifiers { IsClrProjected = projected }) { DeclaringType = api };
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("x", api));
        Expression written = target == "a projected indexer"
            ? new IndexExpression(HandBuiltModel.Node(), receiver, HandBuiltModel.Literal(f.Int32, 0), f.Model.Type("Object"))
            {
                Indexer = new Indexer(f.Model.Type("Object"), [new Parameter("index", f.Int32)], new MemberModifiers { IsClrProjected = true }) { DeclaringType = api },
            }
            : new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Value", property.Type, member: new PropertyResult(property, api, []));
        Expression stored = value == "an owned value" ? new NewExpression(HandBuiltModel.Node(), f.Engine, [], null, [], []) : HandBuiltModel.Literal(f.Int32, 1);

        Assert.Equal(expected, OwnedProvenance.StoreTier(written, stored, f.Clones()));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, "an owned value", OwnershipKind.Owned)]
    [InlineData(true, "a copyable value", OwnershipKind.Unrestricted)]
    [InlineData(false, "an owned value", OwnershipKind.Unrestricted)]
    public void AnInitializerEntryForADotNetPropertyTakesAnOwnedValueOwned(bool projected, string value, OwnershipKind expected)
    {
        var f = new OwnedSlotFragments();
        var api = HandBuiltModel.Class("Api");
        var property = new Property("Value", f.Model.Type("Object"), new MemberModifiers { IsClrProjected = projected }) { DeclaringType = api };
        Expression stored = value == "an owned value" ? new NewExpression(HandBuiltModel.Node(), f.Engine, [], null, [], []) : HandBuiltModel.Literal(f.Int32, 1);

        Assert.Equal(expected, OwnedProvenance.EntryTier(new PropertyResult(property, api, []), stored, f.Clones()));
    }

    private static LocalVariable Lease(OwnershipKind tier, bool readonlyRef)
    {
        var engine = HandBuiltModel.Class("Engine");
        engine.Modifiers = new MemberModifiers { IsOwned = true };
        engine.MethodsList.Add(new Method("Clone", engine, [], new MemberModifiers { IsOwned = true }) { DeclaringType = engine });
        var modifier = new ParameterModifier(readonlyRef, readonlyRef, tier);
        return new LocalVariable("e", engine) { Ownership = tier, IsRef = readonlyRef, IsReadonly = readonlyRef, Parameter = new Parameter("e", engine, modifier) };
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("owned-field", OwnershipKind.Owned)]
    [InlineData("owned-local", OwnershipKind.Owned)]
    [InlineData("ref-local", OwnershipKind.Unrestricted)]
    public void AStoreIsReadAtTheTierItsSlotPromises(string slot, OwnershipKind expected)
    {
        Assert.Equal(expected, OwnedProvenance.OwnershipOf(new Holders().Slot(slot), new CloneDerivation([])));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("linear")]
    [InlineData("affine")]
    [InlineData("unmarked subclass")]
    [InlineData("owned tuple element")]
    public void AStoreIntoAFieldOfANewlyOwnedTypeIsReadAsOwned(string slot)
    {
        var f = new OwnedSlotFragments();
        var pair = OwnedSlotFragments.Tuple(f.Engine, f.Int32);
        var (holder, field) = slot switch
        {
            "linear" => (f.Rig, f.First),
            "affine" => (f.Pass, f.Held),
            "unmarked subclass" => (f.Dog, f.Collar),
            _ => ((IMistType)pair, pair.PositionalFields[0]),
        };
        var target = OwnedSlotFragments.Access(OwnedSlotFragments.Ref(new LocalVariable("h", holder)), field);

        Assert.Equal(OwnershipKind.Owned, OwnedProvenance.OwnershipOf(target, f.Clones()));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("an absent optional struct", false)]
    [InlineData("a default optional struct", false)]
    [InlineData("a default class", false)]
    [InlineData("a frozen optional struct", true)]
    [InlineData("a frozen class", true)]
    public void AnAbsentOrDefaultValueIsFreshAndIsNeitherCopiedNorClonedAtAnOwnedDestination(string source, bool copied)
    {
        var gear = HandBuiltModel.OwnedClass("Gear");
        gear.MethodsList.Add(new Method("Clone", gear, [], new MemberModifiers { IsOwned = true }) { DeclaringType = gear });
        var pack = MistStruct("Pack");
        pack.FieldsList.Add(new Field("Part", gear, OwnershipKind.Unrestricted, default) { DeclaringType = pack });
        var optional = new UnionType([pack, new ClassType("Void", "Standard", new Scope(null), null, null)]);
        Expression value = source switch
        {
            "an absent optional struct" => new ImplicitConversionExpression(HandBuiltModel.Node(), new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, optional), optional, []),
            "a default optional struct" => new DefaultExpression(HandBuiltModel.Node(), optional),
            "a default class" => new DefaultExpression(HandBuiltModel.Node(), gear),
            "a frozen optional struct" => new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("p", optional) { Ownership = OwnershipKind.Frozen }),
            _ => new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("p", gear) { Ownership = OwnershipKind.Frozen }),
        };

        var bound = OwnedProvenance.At(NoClones, OwnershipKind.Owned, value);

        Assert.Equal(copied, bound is CloneExpression);
        Assert.Equal(!copied, ReferenceEquals(bound, value));
    }

    private static bool Clones(Expression bound)
    {
        return bound is CloneExpression || OwnershipAnalyzer.Selected(bound).Any(leaf => leaf is CloneExpression);
    }

    private static string Leaves(Expression bound)
    {
        return bound is CloneExpression ? "whole" : string.Join(" ", OwnershipAnalyzer.Selected(bound).Select(leaf => leaf switch
        {
            CloneExpression { IsLifted: true } => "lifted",
            CloneExpression => "clone",
            NewExpression => "fresh",
            LocalReferenceExpression { Local.Ownership: OwnershipKind.Owned } => "owned",
            MemberAccessExpression => "slot",
            _ => "lease",
        }));
    }

    private static StructType MistStruct(string name)
    {
        return new StructType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()) { Modifiers = new MemberModifiers { IsOwned = true } };
    }

    private sealed class Selections
    {
        private readonly ClassType holder = HandBuiltModel.OwnedClass("Holder");
        private readonly Field main;

        public Selections()
        {
            Gear.MethodsList.Add(new Method("Clone", Gear, [], new MemberModifiers { IsOwned = true }) { DeclaringType = Gear });
            main = new Field("Main", Gear, OwnershipKind.Unrestricted, default) { DeclaringType = holder };
        }

        public Expression Value(string source)
        {
            return source switch
            {
                "a field as a coalesce operand" => Coalesce(Field(new ThisExpression(HandBuiltModel.Node(), holder)), Fresh()),
                "a field as a switch arm" => Switch(Field(new ThisExpression(HandBuiltModel.Node(), holder))),
                "a borrowed ref parameter" => Parameter(new ParameterModifier(false, true, OwnershipKind.Borrowed)),
                "a borrowed ref parameter as a coalesce operand" => Coalesce(Parameter(new ParameterModifier(false, true, OwnershipKind.Borrowed)), Fresh()),
                "a borrowed lease as a coalesce operand" => Coalesce(Parameter(new ParameterModifier(false, false, OwnershipKind.Borrowed)), Fresh()),
                "a field through a frozen this" => Field(This(ThisTier.Frozen)),
                "a field through a frozen this as a coalesce operand" => Coalesce(Field(This(ThisTier.Frozen)), Fresh()),
                "a field through a readonly ref this as a switch arm" => Switch(Field(This(ThisTier.ReadonlyRef))),
                "a field through a borrowed this" => Field(This(ThisTier.Borrowed)),
                "a field through a borrowed this as a coalesce operand" => Coalesce(Field(This(ThisTier.Borrowed)), Fresh()),
                _ => Switch(Field(new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("c", holder) { Ownership = OwnershipKind.Frozen }))),
            };
        }

        public Expression Choice(string source)
        {
            return source switch
            {
                "two constructions" => Coalesce(Fresh(), Fresh()),
                "an owned local and a construction" => Coalesce(new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("o", Gear) { Ownership = OwnershipKind.Owned }), Fresh()),
                _ => Coalesce(Parameter(new ParameterModifier(false, false, OwnershipKind.Borrowed)), Fresh()),
            };
        }

        public ClassType Gear { get; } = HandBuiltModel.OwnedClass("Gear");

        public Expression Mixed(string source)
        {
            var bare = HandBuiltModel.OwnedClass("Bare");
            return source switch
            {
                "an optional lease and a construction" => Coalesce(Lease(Optional(Gear)), Fresh()),
                "a lease and a construction" => Switch(Lease(Gear), Fresh()),
                "an owned local and a lease" => Switch(new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("o", Gear) { Ownership = OwnershipKind.Owned }), Lease(Gear)),
                "a nested selection" => Switch(Switch(Lease(Gear), Fresh()), Fresh()),
                "a chain of optional leases and a construction" => Coalesce(new CoalesceExpression(HandBuiltModel.Node(), Lease(Optional(Gear)), Lease(Optional(Gear)), Optional(Gear)), Fresh()),
                "a field and a construction" => Coalesce(Field(new ThisExpression(HandBuiltModel.Node(), holder)), Fresh()),
                "an optional lease of a type with no Clone and a construction" => new CoalesceExpression(HandBuiltModel.Node(), Lease(Optional(bare)), new NewExpression(HandBuiltModel.Node(), bare, [], null, [], []), bare),
                "two leases" => Switch(Lease(Gear), Lease(Gear)),
                _ => Switch(Fresh(), Fresh()),
            };
        }

        private static UnionType Optional(IMistType member)
        {
            return new UnionType([member, new ClassType("Void", "Standard", new Scope(null), null, null)]);
        }

        private static LocalReferenceExpression Lease(IMistType type)
        {
            return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("p", type)
            {
                Ownership = OwnershipKind.Frozen,
                Parameter = new Parameter("p", type, new ParameterModifier(false, false, OwnershipKind.Frozen)),
            });
        }

        private SwitchExpression Switch(Expression first, Expression second)
        {
            return new SwitchExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(Gear, 0),
                [new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), Gear, null), null, first),
                    new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), Gear, null), null, second)], Gear);
        }

        public Expression Choice(Expression leaf)
        {
            return Switch(leaf);
        }

        private ThisExpression This(ThisTier declared)
        {
            return new ThisExpression(HandBuiltModel.Node(), holder) { DeclaredTier = declared };
        }

        private MemberAccessExpression Field(Expression receiver)
        {
            return new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Main", Gear, member: new FieldResult(main, holder, []));
        }

        private LocalReferenceExpression Parameter(ParameterModifier modifier)
        {
            return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("s", Gear) { Ownership = modifier.Ownership, IsRef = modifier.IsRef, Parameter = new Parameter("s", Gear, modifier) });
        }

        private NewExpression Fresh()
        {
            return new NewExpression(HandBuiltModel.Node(), Gear, [], null, [], []);
        }

        private CoalesceExpression Coalesce(Expression left, Expression right)
        {
            return new CoalesceExpression(HandBuiltModel.Node(), left, right, Gear);
        }

        private SwitchExpression Switch(Expression result)
        {
            return new SwitchExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(Gear, 0), [new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), Gear, null), null, result)], Gear);
        }
    }

    private sealed class Holders
    {
        private readonly ClassType thing = HandBuiltModel.Class("Thing");
        private readonly ClassType holder = HandBuiltModel.OwnedClass("Holder");
        private readonly Field item;

        public Holders()
        {
            thing.MethodsList.Add(new Method("Clone", thing, [], default) { DeclaringType = thing });
            item = new Field("Item", thing, OwnershipKind.Owned, default) { DeclaringType = holder };
            holder.FieldsList.Add(item);
        }

        public Expression Slot(string slot)
        {
            var h = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("h", holder));

            return slot switch
            {
                "owned-field" => Access(h, item),
                "owned-local" => new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("o", thing) { Ownership = OwnershipKind.Owned }),
                _ => new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("r", thing) { IsRef = true, Ownership = OwnershipKind.Owned }),
            };
        }

        private MemberAccessExpression Access(Expression receiver, Field field)
        {
            return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, holder, []));
        }
    }

    private sealed class Types
    {
        private readonly ClassType node = HandBuiltModel.Class("Node");
        private readonly ClassType copy = HandBuiltModel.Class("Copy");
        private readonly ClassType money = HandBuiltModel.Class("Money");
        private readonly ClassType cash = HandBuiltModel.Class("Cash");
        private readonly Method nodeClone;

        public Types()
        {
            var modifiers = new MemberModifiers { IsOwned = true };
            node.Modifiers = copy.Modifiers = cash.Modifiers = new MemberModifiers { IsOwned = true };
            nodeClone = new Method("Clone", node, [], modifiers) { DeclaringType = node };
            node.MethodsList.Add(nodeClone);
            copy.MethodsList.Add(new Method("Clone", copy, [], modifiers) { DeclaringType = copy });
            copy.CloneSource = node;
            copy.CloneSourceType = node;
            money.Modifiers = new MemberModifiers { IsReadonly = true, IsOwned = true };
            cash.MethodsList.Add(new Method("Clone", cash, [], modifiers) { DeclaringType = cash });
            cash.CloneSource = money;
            cash.CloneSourceType = money;
        }

        public HandBuiltModel Model { get; } = new();

        public LocalVariable? Source { get; private set; }

        public CastExpression Cast(string conversion)
        {
            var called = conversion switch
            {
                "clone-through" => new CastOperator(copy, new Parameter("value", node), false, default) { DeclaringType = copy, ClonesThrough = nodeClone },
                "copy" => new CastOperator(cash, new Parameter("value", money), false, default) { DeclaringType = cash, CopiesClone = true },
                _ => Declared(owned: true),
            };

            return new CastExpression(HandBuiltModel.Node(), Operand(called.SourceParameter.Type), called.TargetType,
                [new ConversionFunction(called, called.SourceParameter.Type, called.TargetType)], called.TargetType);
        }

        public CastOperator Declared(bool owned)
        {
            var celsius = HandBuiltModel.OwnedClass("Celsius");
            return new CastOperator(copy, new Parameter("value", celsius), false, new MemberModifiers { IsStatic = true, IsOwned = owned }) { DeclaringType = celsius };
        }

        public LocalReferenceExpression Operand(IMistType type)
        {
            Source = new LocalVariable("source", type) { Ownership = OwnershipKind.Borrowed, Parameter = new Parameter("source", type, new ParameterModifier(false, false, OwnershipKind.Borrowed)) };
            return new LocalReferenceExpression(HandBuiltModel.Node(), Source);
        }
    }
}