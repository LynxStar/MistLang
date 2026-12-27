using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Flow;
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
using Mist.Tests.ProgramAnalysis;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnionMemberLeaseEmissionTests
{
    private readonly LifetimeFragments f = new();
    private readonly StructType gauge = Located("Gauge");
    private readonly StructType meter = Located("Meter");

    [Theory]
    [InlineData(OwnershipKind.Borrowed, "m.AsGaugeOrNull is Gauge _", "ref Gauge e = ref m.StoredGauge;")]
    [InlineData(OwnershipKind.Owned, "m.AsGaugeOrNull is Gauge e", null)]
    public void AnIsOverAUnionLocalBorrowsTheStoredMember(OwnershipKind tier, string test, string? lease)
    {
        var union = new UnionType([gauge, meter]);
        var binding = f.Local("e", gauge, tier);
        var branch = new IfStatement(Is(Ref(f.Local("m", union)), binding, gauge), HandBuiltModel.Block(Return(Ref(binding))), null);

        var emitted = EmittedIn(HandBuiltModel.Block(branch));

        Assert.Contains(test, emitted);
        Assert.Contains("return e;", emitted);
        Assert.Equal(lease is not null, emitted.Contains("StoredGauge", StringComparison.Ordinal));
        if(lease is not null)
        {
            Assert.Contains(lease, emitted);
        }
    }

    [Fact]
    public void ASharedDependentEntryBorrowsTheStoredMemberWithoutReencodingIt()
    {
        var slots = new HandBuiltSlots();
        var model = slots.Refinements.Built;
        var shared = HandBuiltSlots.Generic(Located("SharedGauge<>", SubstructuralDiscipline.Affine), "N", slots.Int);
        var first = slots.Closed(shared, slots.Literal(5));
        var second = slots.Closed(shared, slots.Literal(7));
        var union = model.Interner.GetOrCreateUnionType([first, second, meter]);
        using var routes = SlotRoutes.Enter(model.Model, shared.TypeParametersList);
        var binding = f.Local("e", second, OwnershipKind.Borrowed);
        var branch = new IfStatement(Is(Ref(f.Local("m", union)), binding, second), HandBuiltModel.Block(Return(Ref(binding))), null);

        var emitted = EmittedIn(HandBuiltModel.Block(branch));

        Assert.False(SlotRoutes.IsAnchored(shared.TypeParametersList[0]));
        Assert.Contains("ref Probe.SharedGauge e = ref m.StoredSharedGauge_1_Int32;", emitted);
    }

    [Fact]
    public void AWhileOverAUnionLocalBorrowsTheStoredMemberEachRound()
    {
        var binding = f.Local("e", gauge, OwnershipKind.Borrowed);
        var test = Is(Ref(f.Local("m", new UnionType([gauge, meter]))), binding, gauge);
        var loop = new WhileStatement(test, HandBuiltModel.Block(Return(Ref(binding))));

        var emitted = EmittedIn(HandBuiltModel.Block(loop));

        Assert.Contains("while (m.AsGaugeOrNull is Gauge _)", emitted);
        Assert.Contains("ref Gauge e = ref m.StoredGauge;", emitted);
    }

    [Fact]
    public void ASwitchArmOverAUnionFieldReadsTheStoredMember()
    {
        var union = new UnionType([gauge, meter]);
        var field = new Field("U", union, OwnershipKind.Unrestricted, default) { DeclaringType = f.Box };
        var binding = f.Local("e", gauge, OwnershipKind.Borrowed);
        var other = f.Local("t", meter, OwnershipKind.Borrowed);
        var choice = new SwitchExpression(HandBuiltModel.Node(), Ref(field),
            [Arm(binding, gauge, null, Member(binding, "Rpm", f.Int32)), Arm(other, meter, null, Member(other, "V", f.Int32))], f.Int32);

        var emitted = EmittedIn(HandBuiltModel.Block(Return(choice)));

        Assert.Contains("this.U switch { { AsGaugeOrNull: Gauge _ } => this.U.StoredGauge.Rpm, { AsMeterOrNull: Meter _ } => this.U.StoredMeter.V }", emitted);
    }

    [Fact]
    public void AGuardAndTheArmAfterItReadTheSameStoredMember()
    {
        var union = new UnionType([gauge, meter]);
        var source = f.Local("m", union);
        var first = f.Local("e", gauge, OwnershipKind.Borrowed);
        var second = f.Local("g", gauge, OwnershipKind.Borrowed);
        var choice = new SwitchExpression(HandBuiltModel.Node(), Ref(source),
            [Arm(first, gauge, Member(first, "Ready", f.Boolean), Member(first, "Rpm", f.Int32)),
             Arm(second, gauge, null, Member(second, "Rpm", f.Int32))], f.Int32);

        var emitted = EmittedIn(HandBuiltModel.Block(Return(choice)));

        Assert.Contains("var _ when m is { AsGaugeOrNull: Gauge _ } && m.StoredGauge.Ready => m.StoredGauge.Rpm", emitted);
        Assert.Contains("var _ when m is { AsGaugeOrNull: Gauge _ } => m.StoredGauge.Rpm", emitted);
    }

    [Theory]
    [InlineData(SubstructuralDiscipline.Linear, "o is Gauge _", "ref Gauge e = ref MistOwnership.PresentPayload(ref o)[0];")]
    [InlineData(SubstructuralDiscipline.None, "o is Gauge _", "ref Gauge e = ref MistOwnership.PresentPayload(ref o)[0];")]
    public void AnIsOverAnOptionalBorrowsThePresentPayload(SubstructuralDiscipline discipline, string test, string? lease)
    {
        var payload = Located("Gauge", discipline);
        var optional = new UnionType([payload, new StructType("Void", "Standard", new Scope(null), null, null)]);
        var binding = f.Local("e", payload, OwnershipKind.Borrowed);
        var branch = new IfStatement(Is(Ref(f.Local("o", optional)), binding, null), HandBuiltModel.Block(Return(Ref(binding))), null);

        var emitted = EmittedIn(HandBuiltModel.Block(branch));

        Assert.Contains(test, emitted);
        Assert.Equal(lease is not null, emitted.Contains("PresentPayload", StringComparison.Ordinal));
        if(lease is not null)
        {
            Assert.Contains(lease, emitted);
        }
    }

    [Fact]
    public void AnIsOverANarrowedUnionLocalBorrowsTheMemberTheLocalStores()
    {
        var absent = new StructType("Void", "Standard", new Scope(null), null, null);
        var source = f.Local("m", new UnionType([gauge, meter, absent]));
        var binding = f.Local("e", gauge, OwnershipKind.Borrowed);
        var narrowed = new LocalReferenceExpression(HandBuiltModel.Node(), source, new UnionType([gauge, meter]));
        var branch = new IfStatement(Is(narrowed, binding, gauge), HandBuiltModel.Block(Return(Ref(binding))), null);

        var emitted = EmittedIn(HandBuiltModel.Block(branch));

        Assert.Contains("ref Gauge e = ref m.StoredGauge;", emitted);
    }

    [Fact]
    public void ASwitchArmOverANarrowedUnionLocalReadsTheMemberTheLocalStores()
    {
        var absent = new StructType("Void", "Standard", new Scope(null), null, null);
        var source = f.Local("m", new UnionType([gauge, meter, absent]));
        var binding = f.Local("e", gauge, OwnershipKind.Borrowed);
        var other = f.Local("t", meter, OwnershipKind.Borrowed);
        var narrowed = new LocalReferenceExpression(HandBuiltModel.Node(), source, new UnionType([gauge, meter]));
        var choice = new SwitchExpression(HandBuiltModel.Node(), narrowed,
            [Arm(binding, gauge, null, Member(binding, "Rpm", f.Int32)), Arm(other, meter, null, Member(other, "V", f.Int32))], f.Int32);

        var emitted = EmittedIn(HandBuiltModel.Block(Return(choice)));

        Assert.Contains("=> m.StoredGauge.Rpm", emitted);
        Assert.Contains("=> m.StoredMeter.V", emitted);
    }

    [Fact]
    public void AnIsOverANarrowedOptionalLocalBorrowsThePresentPayload()
    {
        var optional = new UnionType([gauge, new StructType("Void", "Standard", new Scope(null), null, null)]);
        var binding = f.Local("e", gauge, OwnershipKind.Borrowed);
        var narrowed = new LocalReferenceExpression(HandBuiltModel.Node(), f.Local("o", optional), gauge);
        var branch = new IfStatement(Is(narrowed, binding, null), HandBuiltModel.Block(Return(Ref(binding))), null);

        var emitted = EmittedIn(HandBuiltModel.Block(branch));

        Assert.Contains("ref Gauge e = ref MistOwnership.NarrowedPayload(in o);", emitted);
    }

    [Fact]
    public void AnIsOverABorrowedOptionalParameterBindsTheLendersPayload()
    {
        var optional = new UnionType([gauge, new StructType("Void", "Standard", new Scope(null), null, null)]);
        var parameter = new Parameter("o", optional, new ParameterModifier(false, false, OwnershipKind.Borrowed));
        var lent = new LocalVariable("o", optional) { Parameter = parameter, Ownership = OwnershipKind.Borrowed };
        var binding = f.Local("e", gauge, OwnershipKind.Borrowed);
        var branch = new IfStatement(Is(Ref(lent), binding, gauge), HandBuiltModel.Block(Return(Ref(binding))), null);
        var method = f.Function("Spin", HandBuiltModel.Block(branch), parameter);
        using var active = LifetimeLowering.Enter(new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>()));

        var emitted = EmittedMethod(method);

        Assert.True(LendingConvention.ByLocation(parameter));
        Assert.Contains("ref Gauge e = ref o.Member;", emitted);
    }

    [Fact]
    public void APatternOverAParameterKeepsItsCopyWhenAnArgumentAwaits()
    {
        var union = new UnionType([gauge, meter]);
        var parameter = new Parameter("m", union);
        var source = new LocalVariable("m", union) { Parameter = parameter };
        var binding = f.Local("e", gauge, OwnershipKind.Borrowed);
        var awaited = Drop(f.Local("pending", f.Task));
        var call = new InvocationExpression(HandBuiltModel.Node(), Member(binding, "Bump", f.Int32), [awaited], f.Int32, null, [f.Int32]);
        var branch = new IfStatement(Is(Ref(source), binding, gauge), HandBuiltModel.Block(Return(call)), null);
        var method = f.Function("Work", HandBuiltModel.Block(branch), parameter);
        using var active = LifetimeLowering.Enter(new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>()));

        var emitted = EmittedMethod(method);

        Assert.Contains("m.AsGaugeOrNull is Gauge e", emitted);
        Assert.DoesNotContain("StoredGauge", emitted);
    }

    [Fact]
    public void ACallOnAStoredMemberEvaluatesItsAwaitedArgumentBeforeReachingThePayload()
    {
        var owner = f.Local("m", new UnionType([gauge, meter]), OwnershipKind.Owned);
        var binding = f.Local("e", gauge, OwnershipKind.Borrowed);
        var awaited = Drop(f.Local("pending", f.Task));
        var call = new InvocationExpression(HandBuiltModel.Node(), Member(binding, "Add", f.Int32), [awaited], f.Int32, null, [f.Int32]);
        var before = new InvocationExpression(HandBuiltModel.Node(), Member(binding, "Before", f.Int32), [], f.Int32, null, []);
        var branch = new IfStatement(Is(Ref(owner), binding, gauge), HandBuiltModel.Block(Run(before), Return(call)), null);

        var emitted = EmittedIn(HandBuiltModel.Block(Declare(owner, null), branch));

        Assert.Contains("m.AsGaugeOrNull is Gauge _", emitted);
        Assert.Matches(@"(?s)m\.StoredGauge\.Before\(\);.*int (\w+) = await pending;.*return m\.StoredGauge\.Add\(\1\);", emitted);
    }

    [Fact]
    public void ACompoundUpdateReadsTheStoredFieldBeforeAwaitAndWritesItAfterward()
    {
        var owner = f.Local("m", new UnionType([gauge, meter]), OwnershipKind.Owned);
        var binding = f.Local("e", gauge, OwnershipKind.Borrowed);
        var field = new Field("Rpm", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = gauge };
        var target = new MemberAccessExpression(HandBuiltModel.Node(), Ref(binding), field.Name, f.Int32, member: new FieldResult(field, gauge, []));
        var compound = new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add,
            Drop(f.Local("pending", f.Task)), f.Int32, null, IncrementForm.None);
        var branch = new IfStatement(Is(Ref(owner), binding, gauge), HandBuiltModel.Block(Run(compound)), null);

        var emitted = EmittedIn(HandBuiltModel.Block(Declare(owner, null), branch));

        Assert.Matches(@"(?s)var (\w+) = m\.StoredGauge\.Rpm;.*int (\w+) = await pending;.*m\.StoredGauge\.Rpm = \(\1 \+= \2\);", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ANestedPatternUpdateReadsStackStorageInTheEnclosingStatement(bool compound)
    {
        var emitted = NestedSpanUpdate(compound, precedingArgument: false);

        if(compound)
        {
            Assert.Matches(@"(?s)var (\w+) = m\.StoredGauge\.Rpm;.*int (\w+) = scratch\[0\] \+ await pending;.*Observe\(m\.StoredGauge\.Rpm = \(\1 \+= \2\)\);", emitted);
        }
        else
        {
            Assert.Matches(@"(?s)int (\w+) = scratch\[0\];.*int (\w+) = await pending;.*Observe\(m\.StoredGauge\.Add\(\1, \2\)\);", emitted);
        }
    }

    [Theory]
    [InlineData(false, "e.Add(scratch[0], await pending)")]
    [InlineData(true, "e.Rpm += scratch[0] + await pending")]
    public void ANestedPatternUpdateKeepsDirectEvaluationAfterAPrecedingArgument(bool compound, string update)
    {
        var emitted = NestedSpanUpdate(compound, precedingArgument: true);

        Assert.Contains("m.AsGaugeOrNull is Gauge e", emitted);
        Assert.Contains($"Observe(Sink.Risky(), {update});", emitted);
    }

    [Fact]
    public void ACallablePropertyOnTheStoredPayloadIsReadBeforeItsArgumentAwaits()
    {
        var node = HandBuiltModel.Node();
        var owner = f.Local("m", new UnionType([gauge, meter]), OwnershipKind.Owned);
        var binding = f.Local("e", gauge, OwnershipKind.Borrowed);
        var function = new FunctionType([f.Int32], f.Int32);
        var property = new Property("Operation", function, default) { DeclaringType = gauge };
        var callee = new MemberAccessExpression(node, Ref(binding), property.Name, function, member: new PropertyResult(property, gauge, []));
        var call = new InvocationExpression(node, callee, [Drop(f.Local("pending", f.Task))], f.Int32, null, [f.Int32]);
        var branch = new IfStatement(Is(Ref(owner), binding, gauge), HandBuiltModel.Block(Return(call)), null);

        var emitted = EmittedIn(HandBuiltModel.Block(Declare(owner, null), branch));

        Assert.Matches(@"(?s)(\w+) = m\.StoredGauge\.Operation;.*int (\w+) = await pending;.*return \1\(\2\);", emitted);
    }

    [Fact]
    public void AMethodGroupArgumentCapturesItsValueBeforeTheNextArgumentAwaits()
    {
        var node = HandBuiltModel.Node();
        var owner = f.Local("m", new UnionType([gauge, meter]), OwnershipKind.Owned);
        var binding = f.Local("e", gauge, OwnershipKind.Borrowed);
        var function = new FunctionType([], f.Int32);
        var capture = new SlotCapture("Sink.Risky()", f.Int32, f.Int32, f.Call(f.Risky), 0);
        var size = new TypeParameter("N", 0, new Scope(null), null) { IsDependent = true, Domain = f.Int32 };
        var make = ValueRouteProbes.Inferring("Make", f.Int32, size);
        var group = new FunctionReferenceExpression(node, null, make, function) { TypeArguments = [capture.Value], Captures = [capture] };
        var call = new InvocationExpression(node, Member(binding, "Apply", f.Int32),
            [group, Drop(f.Local("pending", f.Task))], f.Int32, null, [function, f.Int32]);
        var branch = new IfStatement(Is(Ref(owner), binding, gauge), HandBuiltModel.Block(Return(call)), null);
        using var routes = SlotRoutes.Enter([size]);

        var emitted = EmittedIn(HandBuiltModel.Block(Declare(owner, null), branch));

        Assert.Matches(@"(?s)System\.Func<int> (\w+) = [^;]*Sink\.Risky\(\)[^;]*;.*int (\w+) = await pending;.*return m\.StoredGauge\.Apply\(\1, \2\);", emitted);
        _ = Assert.Single(Regex.Matches(emitted, @"Sink\.Risky\(\)"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APatternOverSelectedUnionStorageTestsOnceAndBorrowsTheSelectedPayload(bool switchPattern)
    {
        var node = HandBuiltModel.Node();
        var union = new UnionType([gauge, meter]);
        var left = Ref(f.Local("left", union));
        var right = Ref(f.Local("right", union));
        var selector = new SwitchExpression(node, f.Call(f.Risky),
            [new SwitchArm(node, new ComparisonPattern(node, f.Int32, ComparisonKind.Equal, HandBuiltModel.Literal(f.Int32, 0)), null, left),
             new SwitchArm(node, new CatchAllPattern(node, f.Int32, null), null, right)], union);
        var binding = f.Local("e", gauge, OwnershipKind.Borrowed);
        var match = new TypeTestPattern(node, gauge, binding, gauge) { UnionInput = union };
        var read = Member(binding, "Rpm", f.Int32);
        var body = switchPattern
            ? HandBuiltModel.Block(Return(new SwitchExpression(node, selector,
                [new SwitchArm(node, match, null, read),
                 new SwitchArm(node, new CatchAllPattern(node, union, null), null, HandBuiltModel.Literal(f.Int32, 0))], f.Int32)))
            : HandBuiltModel.Block(new IfStatement(new IsPatternExpression(node, selector, match, f.Boolean), HandBuiltModel.Block(Return(read)), null));

        var emitted = EmittedIn(body);

        _ = Assert.Single(Regex.Matches(emitted, @"Risky\(\)"));
        Assert.Contains("? ref left : ref right).StoredGauge", emitted);
        Assert.Contains("AsGaugeOrNull: Gauge _", emitted);
    }

    [Fact]
    public void APatternOfAnOwnedTypeParameterBorrowsTheFieldByReference()
    {
        var parameter = LendingConventionTests.Type("linear type parameter");
        var field = new Field("Held", parameter, OwnershipKind.Unrestricted, default) { DeclaringType = f.Box };
        var binding = f.Local("e", parameter, OwnershipKind.Borrowed);
        var branch = new IfStatement(Is(Ref(field), binding, null), HandBuiltModel.Block(Return(Ref(binding))), null);

        var emitted = EmittedIn(HandBuiltModel.Block(branch));

        Assert.Contains("if (this.Held is T _)", emitted);
        Assert.Contains("ref T e = ref this.Held;", emitted);
    }

    [Theory]
    [InlineData("class")]
    [InlineData("readonly owned struct")]
    public void AMutablePayloadBesideAClassOrACopyableMemberIsStoredInEachCarrierCopy(string beside)
    {
        var plain = HandBuiltModel.OwnedStruct("Plain");
        var union = new UnionType([plain, beside == "class" ? HandBuiltModel.Class("Box") : LendingConventionTests.Type(beside)]);
        var writer = new CSharpWriter();

        UnionCarrierEmitter.Emit("Either", union, new Dictionary<string, UnionType>(), writer);

        var carrier = writer.ToString();
        Assert.Contains("private Plain _slot1;", carrier);
        Assert.Contains("_slot1 = tag == 1 ? (Plain)value : default;", carrier);
        Assert.Contains("1 => _slot1", carrier);
        Assert.Contains("return ref _slot1;", carrier);
        Assert.DoesNotContain("Unsafe.Unbox", carrier);
    }

    [Fact]
    public void TheCarrierStoresOnlyLocatedStructsByReferenceAndACopyReboxesThem()
    {
        var plain = HandBuiltModel.Struct("Tally");
        var union = new UnionType([gauge, plain]);
        var wide = new UnionType([gauge, plain, meter]);
        var writer = new CSharpWriter();
        var counter = 0;

        UnionCarrierEmitter.Emit("Wide", wide, new Dictionary<string, UnionType> { ["Narrow"] = union, ["Wide"] = wide }, writer);
        var carrier = writer.ToString();

        Assert.Contains("public ref Gauge StoredGauge", carrier);
        Assert.Contains("if (_value is not Gauge)", carrier);
        Assert.Contains("if (storage is MistOwnership.LoanLocation<Gauge> lender) return ref lender();", carrier);
        Assert.Contains("return ref System.Runtime.CompilerServices.Unsafe.Unbox<Gauge>(storage);", carrier);
        Assert.DoesNotContain("StoredTally", carrier);
        Assert.Contains("value.IsGauge ? new Wide(1, value.SharedPayload) : new Wide(2, value.AsTally)", carrier);
        Assert.Equal("(u.IsGauge ? (Union_Gauge_Tally)(u.AsGauge) : u)", DerivedCloneEmitter.Copy("u", union, new CloneDerivation([]), ref counter));
    }

    [Fact]
    public void NarrowingAwayTheAbsentMemberKeepsTheBoxOfALocatedStruct()
    {
        var plain = HandBuiltModel.Struct("Tally");
        var present = new UnionType([gauge, plain]);
        var optional = new UnionType([gauge, plain, new StructType("Void", "Standard", new Scope(null), null, null)]);
        var carriers = new Dictionary<string, UnionType> { ["Present"] = present, ["Optional"] = optional };
        var wide = new CSharpWriter();
        var narrow = new CSharpWriter();

        UnionCarrierEmitter.Emit("Optional", optional, carriers, wide);
        UnionCarrierEmitter.Emit("Present", present, carriers, narrow);

        Assert.Contains("case 1: return Present.Sharing(1, SharedPayload);", wide.ToString());
        Assert.Contains("case 2: return (Present)AsTally;", wide.ToString());
        Assert.Contains("internal static Present Sharing(byte tag, object value) => new Present(tag, value);", narrow.ToString());
    }

    [Fact]
    public void ADerivedCloneCopiesAGenericStructClosedWithAUnionOfLocatedStructs()
    {
        var cell = HandBuiltModel.Struct("Cell");
        var parameter = new TypeParameter("T", 0, cell.Scope, cell);
        cell.TypeParametersList.Add(parameter);
        cell.FieldsList.Add(new Field("A", parameter, OwnershipKind.Unrestricted, default) { DeclaringType = cell });
        var closed = new ConstructedType(cell, [new UnionType([gauge, meter])]);
        var plain = new ConstructedType(cell, [HandBuiltModel.Enum("Mode", f.Int32)]);
        var pack = HandBuiltModel.OwnedClass("Pack");
        foreach(var (name, type) in new (string, IMistType)[] { ("C", closed), ("N", new ConstructedType(cell, [closed])), ("M", new UnionType([closed, f.Box])), ("P", plain) })
        {
            pack.FieldsList.Add(new Field(name, type, OwnershipKind.Unrestricted, default) { DeclaringType = pack });
        }

        var model = new HandBuiltModel();
        model.Model.Clones = new CloneDerivation([]);
        var writer = new CSharpWriter();
        var counter = 0;
        using var demand = CloneDemand.Enter(model.Model);

        DerivedCloneEmitter.EmitSlotCopier(pack, writer);
        var emitted = writer.ToString();

        Assert.Equal(["C", "N", "M"], CloneDemand.SlotsNeedingCopy(pack, model.Model.Clones).Select(slot => slot.Name));
        Assert.Contains("this.C = this.C.Clone();", emitted);
        Assert.Contains("this.N = this.N.Clone();", emitted);
        Assert.Matches(@"this\.M\.AsCell\w*\.Clone\(\)", emitted);
        Assert.DoesNotContain("this.P =", emitted);
        Assert.Null(DerivedCloneEmitter.Copy("p", plain, model.Model.Clones, ref counter));
    }

    private static StructType Located(string name, SubstructuralDiscipline discipline = SubstructuralDiscipline.Linear)
    {
        var type = HandBuiltModel.Struct(name);
        type.Modifiers = new MemberModifiers { Discipline = discipline, IsOwned = true };
        return type;
    }

    private IsPatternExpression Is(Expression scrutinee, LocalVariable binding, IMistType? constituent)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), scrutinee, new TypeTestPattern(HandBuiltModel.Node(), binding.Type, binding, constituent), f.Boolean);
    }

    private static SwitchArm Arm(LocalVariable binding, IMistType constituent, Expression? guard, Expression result)
    {
        return new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), binding.Type, binding, constituent), guard, result);
    }

    private static MemberAccessExpression Member(LocalVariable binding, string name, IMistType type)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), Ref(binding), name, type);
    }

    private string NestedSpanUpdate(bool compound, bool precedingArgument)
    {
        var node = HandBuiltModel.Node();
        var owner = f.Local("m", new UnionType([gauge, meter]), OwnershipKind.Owned);
        var binding = f.Local("e", gauge, OwnershipKind.Borrowed);
        var scratch = f.Local("scratch", f.Lease);
        var read = new IndexExpression(node, Ref(scratch), HandBuiltModel.Literal(f.Int32, 0), f.Int32);
        var awaited = Drop(f.Local("pending", f.Task));
        var field = new Field("Rpm", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = gauge };
        var target = new MemberAccessExpression(node, Ref(binding), field.Name, f.Int32, member: new FieldResult(field, gauge, []));
        Expression update = compound
            ? new CompoundAssignmentExpression(node, target, BinaryOperatorKind.Add,
                new BinaryExpression(node, read, BinaryOperatorKind.Add, awaited, f.Int32), f.Int32, null, IncrementForm.None)
            : new InvocationExpression(node, Member(binding, "Add", f.Int32), [read, awaited], f.Int32, null, [f.Int32, f.Int32]);
        var arguments = precedingArgument ? new[] { f.Call(f.Risky), update } : [update];
        var observe = new Method("Observe", f.Void, [.. arguments.Select((_, index) => new Parameter($"value{index}", f.Int32))],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var branch = new IfStatement(Is(Ref(owner), binding, gauge), HandBuiltModel.Block(Declare(scratch, null), Run(f.Call(observe, arguments))), null);
        return EmittedIn(HandBuiltModel.Block(Declare(owner, null), branch));
    }

    private static string EmittedIn(Block body)
    {
        using var active = LifetimeLowering.Enter(new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>()));
        return Emitted(body);
    }
}