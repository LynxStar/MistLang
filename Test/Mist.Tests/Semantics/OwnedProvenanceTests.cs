// Where an owned destination already gets a value nothing else holds, and where the binder has to clone.
// A conversion running a Clone body (newtypes spec Requirement 10.1) IS that clone, so cloning its result
// again runs a second Clone and allocates twice; a newtype's field-by-field copy shares the operand's
// fields and still needs one.

using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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
        Assert.Same(cast, Assert.Single(OwnedProvenance.AtParameters(NoClones, [cast], [new Parameter("taken", cast.Type, new ParameterModifier(false, false, OwnershipKind.Owned))])));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("copy")]
    [InlineData("declared")]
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

    /// <summary>
    /// Owned-fields Requirement 2.3: an owned field read through a holder that neither owns nor leases
    /// it is copied into any destination that keeps the value, and left alone where the destination
    /// aliases it -- a lease or a reference -- or where the holder is owned, which is a move instead.
    /// </summary>
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(OwnershipKind.Unrestricted, false, OwnershipKind.Unrestricted, true)]
    [InlineData(OwnershipKind.Owned, false, OwnershipKind.Unrestricted, true)]
    [InlineData(OwnershipKind.Frozen, false, OwnershipKind.Unrestricted, false)]
    [InlineData(OwnershipKind.Borrowed, false, OwnershipKind.Unrestricted, false)]
    [InlineData(OwnershipKind.Unrestricted, true, OwnershipKind.Unrestricted, false)]
    [InlineData(OwnershipKind.Unrestricted, false, OwnershipKind.Owned, false)]
    public void AnOwnedFieldReadThroughASharedHolder_IsClonedWhereTheDestinationKeepsIt(
        OwnershipKind destination, bool byReference, OwnershipKind holder, bool cloned)
    {
        var holders = new Holders();
        var read = holders.Read(holder);

        var bound = OwnedProvenance.At(NoClones, destination, read, byReference);

        Assert.Equal(cloned, bound is CloneExpression);
        Assert.Same(read, cloned ? ((CloneExpression)bound).Source : bound);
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

        public MemberAccessExpression Read(OwnershipKind holding)
        {
            var local = new LocalVariable("h", holder) { Ownership = holding };
            return Access(new LocalReferenceExpression(HandBuiltModel.Node(), local), item);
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
                "declared-owned" => Declared(owned: true),
                _ => Declared(owned: false),
            };

            return new CastExpression(HandBuiltModel.Node(), Operand(called.SourceParameter.Type), called.TargetType,
                [new ConversionFunction(called, called.SourceParameter.Type, called.TargetType)], called.TargetType);
        }

        public CastOperator Declared(bool owned)
        {
            var celsius = HandBuiltModel.Class("Celsius");
            return new CastOperator(copy, new Parameter("value", celsius), false, new MemberModifiers { IsStatic = true, IsOwned = owned }) { DeclaringType = celsius };
        }

        public LocalReferenceExpression Operand(IMistType type)
        {
            Source = new LocalVariable("source", type) { Parameter = new Parameter("source", type) };
            return new LocalReferenceExpression(HandBuiltModel.Node(), Source);
        }
    }
}