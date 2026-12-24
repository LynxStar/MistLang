using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Backend.ValueRouteProbes;

namespace Mist.Tests.Backend;

/// <summary>
/// The value <see cref="StorageStamping"/> registers for a type argument that holds a value-routed struct.
/// </summary>
[Trait("Tier", "2")]
public sealed class RoutedStampRegistrationTests
{
    private const string Registered = "if(type == typeof(CellHolder))\n        {\n            return CellHolder.__CreateDefault();";

    private readonly HandBuiltSlots slots = new();
    private readonly StructType cell;
    private readonly TypeParameter n;
    private readonly StructType holder;
    private readonly Method blank;
    private readonly TypeParameter t;

    public RoutedStampRegistrationTests()
    {
        cell = Cell(slots, out n);
        holder = HandBuiltModel.Struct("CellHolder");
        holder.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        holder.FieldsList.Add(new Field("cell", slots.Closed(cell, slots.Literal(7)), default, new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = holder });
        blank = new Method("Blank", slots.Int, [], new MemberModifiers { IsStatic = true });
        t = new TypeParameter("T", 0, new Scope(null), null) { DeclaringMethod = blank };
        t.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        blank.TypeParametersList.Add(t);
    }

    [Fact]
    public void AStructHoldingAValueRoutedOneIsRegisteredThoughItDeclaresNoDefault()
    {
        using var routes = SlotRoutes.Enter([n]);

        var (emitted, runtime, _) = Emit(holder);

        Assert.Equal("MistStamp.Array(new T[2])", emitted);
        Assert.Contains(Registered, runtime, StringComparison.Ordinal);
    }

    [Fact]
    public void AStructDerivedFromTheHolderIsRegisteredToo()
    {
        using var routes = SlotRoutes.Enter([n]);
        var derived = HandBuiltModel.Struct("Derived");
        derived.BaseType = holder;

        Assert.Contains("if(type == typeof(Derived))", Emit(derived).Runtime, StringComparison.Ordinal);
    }

    [Fact]
    public void AWitnessWithNoStampOfItsOwnReadsTheHolder()
    {
        using var routes = SlotRoutes.Enter([n]);
        using var witnesses = ClosingWitnesses.Enter([t]);

        var (emitted, runtime, closings) = Emit(holder);

        Assert.Equal("MistArray.Stamp(new T[2], __closing_T.Stamp())", emitted);
        Assert.Contains(Registered, runtime, StringComparison.Ordinal);
        Assert.Contains("return stamp == null ? MistDefault<T>.Value : stamp(Values);", closings, StringComparison.Ordinal);
    }

    [Fact]
    public void AClosingWhoseCSharpTypeOtherClosingsShareIsNotRegistered()
    {
        using var routes = SlotRoutes.Enter([n]);

        Assert.DoesNotContain("typeof(", Emit(slots.Closed(cell, slots.Literal(7))).Runtime.Replace("typeof(T)", "", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void AClosingTheWitnessStampsIsNotRegisteredThoughItDeclaresADefault()
    {
        using var routes = SlotRoutes.Enter([n]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        _ = GenericDefaultShapes.Slot(cell, "size", slots.Int, HandBuiltModel.Literal(slots.Int, 5L));
        var captured = Capture(slots, Count(slots));

        Assert.DoesNotContain("typeof(Probe.Cell", Emit(slots.Closed(cell, captured.Value)).Runtime, StringComparison.Ordinal);
    }

    [Fact]
    public void AStructNestedInAValueRoutedTypeIsNotRegisteredThoughItDeclaresADefault()
    {
        using var routes = SlotRoutes.Enter([n]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        var nested = new StructType("Part", "Probe", new Scope(cell.Scope), cell, null) { Modifiers = cell.Modifiers };
        _ = GenericDefaultShapes.Slot(nested, "size", slots.Int, HandBuiltModel.Literal(slots.Int, 5L));

        Assert.DoesNotContain("__CreateDefault(", Emit(nested).Runtime, StringComparison.Ordinal);
    }

    [Fact]
    public void AnArrayOfAStructNestedInAValueRoutedTypeIsStampedWithTheEnclosingSlot()
    {
        using var routes = SlotRoutes.Enter([n]);
        using var within = BodyEmitter.Within(cell);
        var nested = new StructType("Part", "Probe", new Scope(cell.Scope), cell, null) { Modifiers = cell.Modifiers };
        nested.FieldsList.Add(new Field("size", slots.Int, default, new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = nested });

        Assert.True(StructStamp.Stamps(nested));
        Assert.Equal("Part.__CreateDefault(__N)", StructStamp.Of(nested, new DiagnosticBag()));
    }

    [Fact]
    public void AWitnessSuppliesTheDeclaredDefaultOfAStructClosedOverAValueRoutedOneItDoesNotHold()
    {
        using var routes = SlotRoutes.Enter([n]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        var top = Top(holdsParameter: false);
        var closed = slots.Closed(top, slots.Closed(cell, Capture(slots, Count(slots)).Value));

        Assert.EndsWith(", null) { Declared = __s => " + TypeNameEmitter.Emit(closed) + ".__CreateDefault() }", BodyEmitter.Witness(closed, null), StringComparison.Ordinal);
        Assert.EndsWith(", null) { Declared = __s => Probe.Top<T>.__CreateDefault() }", BodyEmitter.Witness(slots.Closed(top, t), null), StringComparison.Ordinal);
    }

    [Fact]
    public void AnElementHoldingAWitnessedParameterKeepsItsDeclaredDefaultAroundTheParametersStamp()
    {
        using var routes = SlotRoutes.Enter([n]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        var closed = slots.Closed(Top(holdsParameter: true), t);

        Assert.Equal("Probe.Top<T>.__CreateDefault(() => __closing_T.Stamp())", StructStamp.Of(closed, new DiagnosticBag()));
        Assert.EndsWith("{ Declared = __s => Probe.Top<T>.__CreateDefault(() => __closing_T.Stamp()) }", BodyEmitter.Witness(closed, null), StringComparison.Ordinal);
        Assert.DoesNotContain("__CreateDefault", StructStamp.ForStaticStorage(closed, new DiagnosticBag()), StringComparison.Ordinal);
    }

    [Fact]
    public void AWitnessDefaultStartsArraysAndLeavesStaticStorageAtTheZero()
    {
        using var routes = SlotRoutes.Enter([n]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        var closings = new CSharpWriter();
        _ = BodyEmitter.Witness(slots.Closed(Top(holdsParameter: false), t), null);

        ClosingWitnesses.Emit(closings);
        ClosingWitnesses.Reset();

        Assert.Contains("return Declared != null ? Declared(Values) : stamp == null ? default(T) : stamp(Values);", Unix(closings), StringComparison.Ordinal);
        Assert.Contains("return stamp == null ? default(T) : stamp(Values);", Unix(closings), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "MistDefault<T>.Value")]
    [InlineData(true, "(MistDefault<T>.Value, default(int))")]
    public void AnElementHoldingAnUnwitnessedParameterKeepsItsDeclaredDefaultAroundTheHoldersValue(bool inTuple, string value)
    {
        using var routes = SlotRoutes.Enter([n]);
        using var within = BodyEmitter.Within(cell);
        using var stamping = StorageStamping.Enter(slots.Refinements.Built.Model);
        var closed = slots.Closed(NestedTop(), inTuple ? new TupleType([t, Number()]) : t);
        var name = TypeNameEmitter.Emit(closed);

        Assert.Equal($"{name}.__CreateDefault(__N, () => {value})", StructStamp.Of(closed, new DiagnosticBag()));
        Assert.StartsWith($"{name}.__FromParts(__N, default(int), ", StructStamp.ForStaticStorage(closed, new DiagnosticBag()), StringComparison.Ordinal);
    }

    [Fact]
    public void AnElementThatDeclaresNoDefaultStartsTheParametersPartFromTheHolder()
    {
        using var routes = SlotRoutes.Enter([n]);
        using var within = BodyEmitter.Within(cell);
        using var stamping = StorageStamping.Enter(slots.Refinements.Built.Model);
        var pair = NestedTop(declares: false);

        Assert.Contains(", MistDefault<T>.Value, ", StructStamp.Of(slots.Closed(pair, t), new DiagnosticBag()), StringComparison.Ordinal);
        Assert.Contains(", default(T), ", StructStamp.ForStaticStorage(slots.Closed(pair, t), new DiagnosticBag()), StringComparison.Ordinal);
    }

    [Fact]
    public void AWitnessDeclaresTheDefaultItsStampLeavesOutForStaticStorage()
    {
        using var routes = SlotRoutes.Enter([n]);
        using var witnesses = ClosingWitnesses.Enter([]);
        using var within = BodyEmitter.Within(cell);
        using var stamping = StorageStamping.Enter(slots.Refinements.Built.Model);
        var closed = slots.Closed(NestedTop(), t);
        var name = TypeNameEmitter.Emit(closed);

        var witness = BodyEmitter.Witness(closed, null);

        Assert.Contains($"static __s => {name}.__FromParts(((int)__s[0]), default(int), default(T), ", witness, StringComparison.Ordinal);
        Assert.EndsWith($"{{ Declared = __s => {name}.__CreateDefault(((int)__s[0]), () => MistDefault<T>.Value) }}", witness, StringComparison.Ordinal);
        Assert.DoesNotContain("Declared", BodyEmitter.Witness(slots.Closed(NestedTop(), Number()), null), StringComparison.Ordinal);
    }

    [Fact]
    public void AWitnessBuiltInAStructSuppliesTheDefaultOfAStructThatKeepsADefaultWitness()
    {
        var host = Top(holdsParameter: false);
        var kept = Top(holdsParameter: false);
        using var routes = SlotRoutes.Enter([n]);
        using var witnesses = ClosingWitnesses.Enter([t, host.TypeParametersList[0]]);
        host.TypeParametersList[0].ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Default));
        kept.TypeParametersList[0].ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Default));
        var closed = slots.Closed(kept, host.TypeParametersList[0]);
        using var within = BodyEmitter.Within(host);

        Assert.Contains("=> Probe.Top<U>.__CreateDefault(", BodyEmitter.Witness(closed, null), StringComparison.Ordinal);
    }

    [Fact]
    public void ARegisteredDefaultThatReadsACapturedValueIsRefused()
    {
        var top = Top(holdsParameter: false);
        using var routes = SlotRoutes.Enter([n]);
        using var witnesses = ClosingWitnesses.Enter([top.TypeParametersList[0]]);
        using var representation = StampRepresentation.Enter([t], holdsWitnesses: true);
        var diagnostics = new DiagnosticBag();
        using var emission = EmissionDiagnostics.Enter(diagnostics);

        var runtime = Emit(slots.Closed(top, slots.Closed(cell, Capture(slots, Count(slots)).Value))).Runtime;

        Assert.Contains("return default;", runtime, StringComparison.Ordinal);
        var refusal = Assert.Single(diagnostics.ToImmutableArray(), diagnostic => diagnostic.Number.Value == "MIST0499");
        Assert.Contains("cannot be read in the starting value of 'Top<", refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void ADefaultClosedInACopyOverARunTimeClosingIsRegisteredWhereItReadsNoCapturedValue(bool copied, bool reads, bool registers)
    {
        var model = slots.Refinements.Built.Model;
        var hold = Generic("Hold<>");
        var held = hold.TypeParametersList[0];
        var top = Top(holdsParameter: false);
        var unit = new CompilationUnit { SourcePath = "hold.mist" };
        unit.Types.Add(hold);
        model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        _ = model.RegisterType(hold);
        _ = copied ? GenericDefaultShapes.Slot(hold, "either", slots.Refinements.Built.Interner.GetOrCreateUnionType([held, slots.Int])) : null;
        _ = reads ? GenericDefaultShapes.Slot(top, "part", top.TypeParametersList[0]) : null;
        var closing = slots.Closed(cell, slots.Capture(new LocalVariable("n", slots.Int)).Value);
        _ = slots.Closed(hold, closing);
        using var routes = SlotRoutes.Enter([n]);
        using var anchors = SlotAnchors.Enter([]);
        using var copies = UnionSpecialization.Enter(model, new DiagnosticBag());
        var diagnostics = new DiagnosticBag();
        using var emission = EmissionDiagnostics.Enter(diagnostics);

        var runtime = Emit(slots.Closed(top, held)).Runtime;

        Assert.Equal(registers, runtime.Contains($"if(type == typeof({TypeNameEmitter.Emit(slots.Closed(top, closing))}))", StringComparison.Ordinal));
        Assert.DoesNotContain(diagnostics.ToImmutableArray(), diagnostic => diagnostic.Number.Value == "MIST0499");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABareNestedStructsWitnessCarriesTheValuesItsEnclosingTypeLends(bool generic)
    {
        var buffer = HandBuiltModel.Class("Buffer<>");
        var held = new TypeParameter("H", 0, buffer.Scope, buffer);
        buffer.TypeParametersList.Add(held);
        held.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        var nested = new StructType(generic ? "Slot<>" : "Slot", "Probe", new Scope(buffer.Scope), buffer, null) { Modifiers = cell.Modifiers };
        _ = GenericDefaultShapes.Slot(nested, "K", held);
        nested.TypeParametersList.AddRange(generic ? [new TypeParameter("U", 0, nested.Scope, nested)] : []);
        IMistType bare = generic ? slots.Closed(nested, Number()) : nested;
        using var routes = SlotRoutes.Enter([n]);
        using var witnesses = ClosingWitnesses.Enter([t, held], lent: [held]);
        using var stamping = StorageStamping.Enter(slots.Refinements.Built.Model);

        Assert.EndsWith(".Plain", BodyEmitter.Witness(bare, null), StringComparison.Ordinal);

        using var within = BodyEmitter.Within(buffer);
        var witness = BodyEmitter.Witness(bare, null);

        Assert.Contains("([..__closing_H.Values], ", witness, StringComparison.Ordinal);
        Assert.Contains(".__closing_H.Same([..__closing_H.Values])", witness, StringComparison.Ordinal);
        Assert.Contains(".__CreateDefault(__closing_H, () => __closing_H.Stamp())", witness, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StorageOfAnyStructNestedInALendingTypeKeepsTheWitnessItReads(bool mentions)
    {
        var buffer = HandBuiltModel.Class("Buffer<>");
        var held = new TypeParameter("H", 0, buffer.Scope, buffer);
        buffer.TypeParametersList.Add(held);
        held.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        var nested = new StructType("Slot", "Probe", new Scope(buffer.Scope), buffer, null) { Modifiers = cell.Modifiers };
        _ = GenericDefaultShapes.Slot(nested, "J", Number(), HandBuiltModel.Literal(Number(), 7L));

        if(mentions)
        {
            _ = GenericDefaultShapes.Slot(nested, "K", held);
        }

        using var routes = SlotRoutes.Enter([n]);
        using var witnesses = ClosingWitnesses.Enter([t, held], lent: [held]);
        using var stamping = StorageStamping.Enter(slots.Refinements.Built.Model);
        using var within = BodyEmitter.Within(buffer);

        var name = TypeNameEmitter.Emit(nested);
        var witness = BodyEmitter.Witness(nested, null);

        Assert.Contains($"({name})__h : {name}.__FromParts(__closing_H, default(int), {(mentions ? "__closing_H.StaticStamp(), " : "")}", witness, StringComparison.Ordinal);
        Assert.Contains($"{{ Declared = __s => {name}.__CreateDefault(__closing_H", witness, StringComparison.Ordinal);
        Assert.StartsWith($"{name}.__CreateDefault(__closing_H", StructStamp.Of(nested, new DiagnosticBag()), StringComparison.Ordinal);
    }

    [Fact]
    public void AStaticOfAStructThatKeepsAnotherWitnessStartsWithTheWitness()
    {
        var top = Top(holdsParameter: true);
        using var routes = SlotRoutes.Enter([n]);
        using var witnesses = ClosingWitnesses.Enter([t, top.TypeParametersList[0]]);
        using var representation = StampRepresentation.Enter([t], holdsWitnesses: true);
        using var stamping = StorageStamping.Enter(slots.Refinements.Built.Model);

        var witness = BodyEmitter.Witness(slots.Closed(top, t), null);

        Assert.Contains("(Probe.Top<T>)__h : Probe.Top<T>.__FromParts(__closing_T, default(int), __closing_T.StaticStamp(), ", witness, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("itself", "Probe.Top<T>.__FromParts(default(int), __closing_T.StaticStamp(), ")]
    [InlineData("in a tuple", "(__closing_T.StaticStamp(), default(int))")]
    [InlineData("in a struct", "Probe.Outer<T>.__FromParts(Probe.Top<T>.__FromParts(default(int), __closing_T.StaticStamp(), ")]
    [InlineData("in a base", "Probe.Derived<T>.__FromParts(default(int), __closing_T.StaticStamp(), ")]
    public void AStaticOfATypeThatHoldsAWitnessedParameterStartsFromTheZeroAroundItsSlot(string held, string zero)
    {
        using var routes = SlotRoutes.Enter([n]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        using var stamping = StorageStamping.Enter(slots.Refinements.Built.Model);
        var top = Top(holdsParameter: true);

        var witness = BodyEmitter.Witness(held switch
        {
            "in a tuple" => new TupleType([t, Number()]),
            "in a struct" => slots.Closed(Around("Outer<>", top, inherits: false), t),
            "in a base" => slots.Closed(Around("Derived<>", top, inherits: true), t),
            _ => slots.Closed(top, t),
        }, null);

        Assert.Matches(@"__s => MistStamp\.Static\(typeof\((.+)\)\) is \{ \} __h \? \(\1\)__h : " + Regex.Escape(zero), witness);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AStaticThatLosesNoSlotStartsFromTheClrZero(bool routed, bool holdsParameter)
    {
        using var routes = SlotRoutes.Enter(routed ? [n] : []);
        using var witnesses = ClosingWitnesses.Enter([t]);
        using var stamping = StorageStamping.Enter(slots.Refinements.Built.Model);

        Assert.Contains(", null) { Declared = ", BodyEmitter.Witness(slots.Closed(Top(holdsParameter), t), null), StringComparison.Ordinal);
    }

    [Fact]
    public void AnOperatorOfANestedStructReadsALentWitnessFromItsOperand()
    {
        var buffer = HandBuiltModel.Class("Buffer<>");
        var held = new TypeParameter("H", 0, buffer.Scope, buffer);
        buffer.TypeParametersList.Add(held);
        var nested = new StructType("Slot", "Probe", new Scope(buffer.Scope), buffer, null);
        var twice = new Method("Twice", slots.Int, [new Parameter("a", nested)], new MemberModifiers { IsStatic = true }) { DeclaringType = nested };
        using var routes = SlotRoutes.Enter([n]);
        using var witnesses = ClosingWitnesses.Enter([held], lent: [held]);

        Assert.Equal("a.__closing_H", BodyEmitter.OperandRead(twice, held));
    }

    [Fact]
    public void AWitnessOfAZeroDefaultCarriesNone()
    {
        using var routes = SlotRoutes.Enter([n]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        var zero = HandBuiltModel.Struct("Zero<>");
        zero.TypeParametersList.Add(new TypeParameter("U", 0, zero.Scope, zero));

        Assert.EndsWith(", null)", BodyEmitter.Witness(slots.Closed(zero, t), null), StringComparison.Ordinal);
    }

    [Fact]
    public void StaticStorageReadThroughAWitnessTakesNoDeclaredDefault()
    {
        using var routes = SlotRoutes.Enter([n]);
        var point = HandBuiltModel.Struct("Pt");
        _ = GenericDefaultShapes.Slot(point, "X", slots.Int, HandBuiltModel.Literal(slots.Int, 5L));

        var (emitted, runtime, closings) = EmitStatic(point);

        Assert.Equal("__closing_T.StaticStamp()", emitted);
        Assert.Contains("return stamp == null ? MistStamp.Static(typeof(T)) is T held ? held : default(T) : stamp(Values);", closings, StringComparison.Ordinal);
        Assert.DoesNotContain("typeof(Pt)", StaticLookup(runtime), StringComparison.Ordinal);
    }

    [Fact]
    public void StaticStorageKeepsTheSlotOfAHolderNoStampableParameterReceives()
    {
        using var routes = SlotRoutes.Enter([n]);

        var (_, runtime, _) = EmitStatic(holder);

        Assert.Contains(Registered, StaticLookup(runtime), StringComparison.Ordinal);
    }

    [Fact]
    public void AStaticStructPassesTheStaticRuleToThePartItsParameterFills()
    {
        using var routes = SlotRoutes.Enter([n]);
        var wrap = HandBuiltModel.Struct("Wrap");
        wrap.FieldsList.Add(new Field("cell", slots.Closed(cell, slots.Literal(7)), default, new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = wrap });
        var filled = new TypeParameter("T", 0, wrap.Scope, wrap);
        wrap.TypeParametersList.Add(filled);
        wrap.FieldsList.Add(new Field("value", filled, default, new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = wrap });
        using var witnesses = ClosingWitnesses.Enter([t]);
        var closed = slots.Closed(wrap, t);

        Assert.Contains("__closing_T.StaticStamp()", StructStamp.ForStaticStorage(closed, new DiagnosticBag()), StringComparison.Ordinal);
        Assert.Contains("__closing_T.Stamp()", StructStamp.Of(closed, new DiagnosticBag()), StringComparison.Ordinal);
    }

    [Fact]
    public void AProgramThatRoutesNoSlotByValueRegistersNothingForTheHolder()
    {
        using var routes = SlotRoutes.Enter([]);

        Assert.DoesNotContain("CellHolder", Emit(holder).Runtime, StringComparison.Ordinal);
    }

    private static StructType Top(bool holdsParameter)
    {
        var top = HandBuiltModel.Struct("Top<>");
        var u = new TypeParameter("U", 0, top.Scope, top);
        top.TypeParametersList.Add(u);
        _ = GenericDefaultShapes.Slot(top, "N", Number(), HandBuiltModel.Literal(Number(), 7L));

        if(holdsParameter)
        {
            u.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
            _ = GenericDefaultShapes.Slot(top, "V", u);
        }

        return top;
    }

    private StructType Around(string name, StructType top, bool inherits)
    {
        var around = HandBuiltModel.Struct(name);
        var u = new TypeParameter("U", 0, around.Scope, around);
        around.TypeParametersList.Add(u);
        u.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        var closed = slots.Closed(top, u);
        _ = inherits ? around.BaseType = closed : GenericDefaultShapes.Slot(around, "T", closed).Type;
        return around;
    }

    private static StructType Number()
    {
        return new StructType("Int32", "Standard", new Scope(null), null, null) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Public, IsIntrinsic = true } };
    }

    private StructType NestedTop(bool declares = true)
    {
        var top = new StructType("Top<>", "Probe", new Scope(cell.Scope), cell, null) { Modifiers = cell.Modifiers };
        var u = new TypeParameter("U", 0, top.Scope, top);
        u.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        top.TypeParametersList.Add(u);
        _ = GenericDefaultShapes.Slot(top, "K", Number(), declares ? HandBuiltModel.Literal(Number(), 7L) : null);
        _ = GenericDefaultShapes.Slot(top, "V", u);
        return top;
    }

    private (string Emitted, string Runtime, string Closings) Emit(IMistType argument)
    {
        var model = slots.Refinements.Built.Model;
        model.GenericCalls.Record(blank, [argument]);
        var creation = new ArrayCreationExpression(HandBuiltModel.Node(), t, HandBuiltModel.Literal(slots.Int, 2L), t);
        var writer = new CSharpWriter();
        var runtime = new CSharpWriter();
        var closings = new CSharpWriter();

        using(StorageStamping.Enter(model))
        {
            BodyEmitter.EmitExpression(creation, writer, new DiagnosticBag());
            StorageStamping.Emit(runtime);
            ClosingWitnesses.Emit(closings);
        }

        return (writer.ToString(), Unix(runtime), Unix(closings));
    }

    private (string? Emitted, string Runtime, string Closings) EmitStatic(IMistType argument)
    {
        var registry = HandBuiltModel.Class("Reg");
        var last = new TypeParameter("T", 0, registry.Scope, registry);
        registry.TypeParametersList.Add(last);
        _ = slots.Closed(registry, argument);
        var runtime = new CSharpWriter();
        var closings = new CSharpWriter();
        using var witnesses = ClosingWitnesses.Enter([last]);
        using var stamping = StorageStamping.Enter(slots.Refinements.Built.Model);

        var emitted = StructStamp.ForStaticStorage(last, new DiagnosticBag());
        StorageStamping.Emit(runtime);
        ClosingWitnesses.Emit(closings);
        return (emitted, Unix(runtime), Unix(closings));
    }

    private static string StaticLookup(string runtime)
    {
        return runtime[runtime.IndexOf("object Static(", StringComparison.Ordinal)..];
    }

    private static string Unix(CSharpWriter writer)
    {
        return writer.ToString().Replace("\r\n", "\n", StringComparison.Ordinal);
    }
}