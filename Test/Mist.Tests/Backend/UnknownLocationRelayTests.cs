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

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnknownLocationRelayTests
{
    private readonly QualifiedFixture shape = new(withDefault: true);

    [Fact]
    public void ALocationTypedByTheClosingIsLentThroughARelayThatKnowsIt()
    {
        var box = Box(out _, out var bump);
        var call = Call(View(box), bump);
        using var relays = UnknownLocationRelays.Enter([call]);

        var name = UnknownLocationRelays.Of(Call(View(box), bump))?.Name;
        var written = Emit(box);

        Assert.NotNull(name);
        Assert.StartsWith($"view.{name}(ref ", BodyEmitter.Render(call, new DiagnosticBag()), StringComparison.Ordinal);
        Assert.StartsWith($"public {TypeNameEmitter.Emit(shape.Integer)} {name}(ref object item)", written, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyAClosingThatIsObjectIsLentTheLocationAClosureCanRetype()
    {
        var written = Relayed(out var element, out var held);

        Assert.Contains(
            $"return this.Bump(ref (typeof({element.Name}) == typeof(object) ? ref System.Runtime.CompilerServices.Unsafe.As<object, {element.Name}>(ref item) : ref {held}));",
            written, StringComparison.Ordinal);
    }

    [Fact]
    public void AParameterDeclaredWithUnknownIsAlreadyObjectAndHasNoRelay()
    {
        var box = shape.Fragment.Class("Box");
        _ = DeclarationFragments.Parameter(box, box.Scope, "T");
        var bump = DeclarationFragments.Method(box, "Bump", shape.Integer);
        bump.ParametersList.Add(Lent("item", UnknownType.Instance));
        using var relays = UnknownLocationRelays.Enter([Call(View(box), bump)]);

        Assert.Null(UnknownLocationRelays.Of(Call(View(box), bump)));
    }

    [Fact]
    public void ADefaultTheClassClosesWithUnknownHasNoRelay()
    {
        shape.Slot.ParametersList.Add(Lent("item", shape.Slot.ReturnType));
        var two = shape.Fragment.Class("Two");
        _ = DeclarationFragments.Parameter(two, two.Scope, "S");
        two.BaseAbstractTypes.Add(new ConstructedType(shape.Contract, [UnknownType.Instance]));
        using var relays = UnknownLocationRelays.Enter([Call(View(two), shape.Slot)]);

        Assert.Null(UnknownLocationRelays.Of(Call(View(two), shape.Slot)));
    }

    [Fact]
    public void ADefaultWhoseClosingIsSpelledDynamicIsCalledAsTheClassRestatesIt()
    {
        var other = DeclarationFragments.Parameter(shape.Contract, shape.Contract.Scope, "F");
        shape.Slot.ParametersList.Add(Lent("item", other));
        var two = shape.Fragment.Class("Two");
        var element = DeclarationFragments.Parameter(two, two.Scope, "S");
        var list = shape.Fragment.Class("Chain");
        _ = DeclarationFragments.Parameter(list, list.Scope, "V");
        two.BaseAbstractTypes.Add(new ConstructedType(shape.Contract, [View(list), element]));
        using var relays = UnknownLocationRelays.Enter([Call(View(two), shape.Slot)]);

        Assert.Contains("return ((dynamic)this).Pick(ref ", Emit(two), StringComparison.Ordinal);
    }

    [Fact]
    public void TheValueLentIsUnboxedAndNeverConverted()
    {
        var written = Relayed(out var element, out var held);

        Assert.Contains($"var {held} = ({element.Name})item;", written, StringComparison.Ordinal);
    }

    [Fact]
    public void TheLocationIsStoredBackOnlyWhereTheMemberChangedTheValue()
    {
        var written = Relayed(out _, out var held);
        var entered = IdentifierSpelling.Generated("__entered", "item");

        Assert.Contains($"object {entered} = {held};", written, StringComparison.Ordinal);
        Assert.Contains($"RuntimeHelpers.Equals({entered}, {held})) {{ item = {held}; }}", written, StringComparison.Ordinal);
    }

    [Fact]
    public void AParameterAUnionFillsIsEnteredThroughItsCarrierAndStoredBackAsTheHeldObject()
    {
        var box = Box(out var element, out var bump);
        var held = IdentifierSpelling.Generated("__held", "item");
        using var filled = HeldUnions.Enter([element]);
        using var relays = UnknownLocationRelays.Enter([Call(View(box), bump)]);

        var written = Emit(box);

        Assert.Contains($"var {held} = MistUnion.Enter<{element.Name}>(item);", written, StringComparison.Ordinal);
        Assert.Contains($"{{ item = MistUnion.Held({held}); }}", written, StringComparison.Ordinal);
    }

    [Fact]
    public void ACarrierIsEnteredByTheExactTypeOfAMemberOnlyWhereARelayLendsOne()
    {
        var box = Box(out var element, out var bump);
        using var filled = HeldUnions.Enter([element]);

        Assert.DoesNotContain("ICarrier.Enter", Carrier(), StringComparison.Ordinal);

        using var relays = UnknownLocationRelays.Enter([Call(View(box), bump)]);
        var (number, text) = (TypeNameEmitter.Emit(shape.Integer), TypeNameEmitter.Emit(shape.Text));

        Assert.Contains(
            $"=> value is {number} ? new Entered(1, ({number})value) : value is {text} ? new Entered(2, ({text})value) : value;",
            Carrier(), StringComparison.Ordinal);
    }

    [Fact]
    public void ADefaultIsRelayedOnTheViewedClassAtItsClosing()
    {
        shape.Slot.ParametersList.Add(Lent("item", shape.Slot.ReturnType));
        var two = shape.Fragment.Class("Two");
        var element = DeclarationFragments.Parameter(two, two.Scope, "S");
        var closing = new ConstructedType(shape.Contract, [element]);
        two.BaseAbstractTypes.Add(closing);
        using var relays = UnknownLocationRelays.Enter([Call(View(two), shape.Slot)]);

        Assert.Contains($"return (({TypeNameEmitter.Emit(closing)})this).Pick(ref ", Emit(two), StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyACallThatLendsALocationTypedByUnknownHasARelay()
    {
        var box = Box(out _, out var bump);
        var tally = DeclarationFragments.Method(box, "Tally", shape.Integer);
        tally.ParametersList.Add(Lent("count", shape.Integer));
        var known = new ConstructedType(box, [shape.Text]);
        using var relays = UnknownLocationRelays.Enter([Call(known, bump), Call(View(box), tally)]);

        Assert.Null(UnknownLocationRelays.Of(Call(known, bump)));
        Assert.Null(UnknownLocationRelays.Of(Call(View(box), tally)));
        Assert.Empty(Emit(box));
    }

    [Fact]
    public void AValueHeldAsUnknownEntersTheClosingInsideTheRelay()
    {
        var box = Box(out var element, out _);
        var look = Look(box, element);
        var call = Call(View(box), look, [Local("held", UnknownType.Instance), HandBuiltModel.Literal(shape.Integer)]);
        using var relays = UnknownLocationRelays.Enter([call]);

        var name = UnknownLocationRelays.Of(call)?.Name;

        Assert.NotNull(name);
        Assert.StartsWith($"view.{name}(held, ", BodyEmitter.Render(call, new DiagnosticBag()), StringComparison.Ordinal);
        Assert.Equal($"public {TypeNameEmitter.Emit(shape.Integer)} {name}(object item, {TypeNameEmitter.Emit(shape.Integer)} count) => this.Look(({element.Name})item, count);", Emit(box));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARelayOfAMemberThatAlsoTakesARelevantStructPassesItsConstructionStateOn(bool lendsStruct)
    {
        var relevant = new LifetimeFragments().RelevantStruct("Lease");
        var box = Box(out var element, out _);
        box.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        var look = new Method(
            "Look", shape.Integer, [new Parameter("item", element), lendsStruct ? Lent("lease", relevant) : new Parameter("lease", relevant)],
            new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = box,
            Body = HandBuiltModel.Block(),
        };
        box.MethodsList.Add(look);
        var call = Call(View(box), look, [Local("held", UnknownType.Instance), Local("mine", relevant)]);
        using var construction = ConstructionLowering.Enter();
        using var relays = UnknownLocationRelays.Enter([call]);

        var name = UnknownLocationRelays.Of(call)?.Name;
        var written = Emit(box);

        Assert.NotNull(name);
        Assert.StartsWith($"view.{name}(", BodyEmitter.Render(call, new DiagnosticBag()), StringComparison.Ordinal);
        Assert.Contains($"{name}(object item, {(lendsStruct ? "ref " : "")}{TypeNameEmitter.Emit(relevant)} lease) => this.Look(({element.Name})item, {(lendsStruct ? "ref " : "")}lease);", written, StringComparison.Ordinal);
        Assert.Contains($"internal {TypeNameEmitter.Emit(shape.Integer)} {name}(MistConstruction.Call {ConstructionLowering.CallParameter}, object item, ", written, StringComparison.Ordinal);
        Assert.EndsWith(
            $"=> this.Look({ConstructionLowering.CallParameter}, ({element.Name})item, {(lendsStruct ? $"ref lease, ref {ConstructionLowering.RefParameter(look.ParametersList[1])}" : "lease")});",
            written, StringComparison.Ordinal);
    }

    [Fact]
    public void AnArgumentTheRuntimeBinderReadsAsDynamicIsLeftToIt()
    {
        var box = Box(out var element, out _);
        var look = Look(box, element);
        var count = HandBuiltModel.Literal(shape.Integer);
        var read = new MemberAccessExpression(HandBuiltModel.Node(), Local("view", View(box)), "Value", UnknownType.Instance);
        using var relays = UnknownLocationRelays.Enter([Call(View(box), look, [read, count]), Call(View(box), look, [Local("text", shape.Text), count])]);

        Assert.Empty(Emit(box));
    }

    [Fact]
    public void ADefaultSelectedAtOneOfTwoClosingsTakesTheValueAtThatClosing()
    {
        shape.Slot.ParametersList.Add(new Parameter("item", shape.Slot.ReturnType));
        var two = shape.Fragment.Class("Two");
        var element = DeclarationFragments.Parameter(two, two.Scope, "S");
        var closing = new ConstructedType(shape.Contract, [element]);
        two.BaseAbstractTypes.AddRange([closing, shape.OfInt]);
        var call = Call(View(two), shape.Slot, [Local("held", UnknownType.Instance)], new ConstructedType(shape.Contract, [UnknownType.Instance]));
        using var relays = UnknownLocationRelays.Enter([call]);

        Assert.StartsWith($"view.{UnknownLocationRelays.Of(call)?.Name}(held", BodyEmitter.Render(call, new DiagnosticBag()), StringComparison.Ordinal);
        Assert.EndsWith($"(object item) => (({TypeNameEmitter.Emit(closing)})this).Pick(({element.Name})item);", Emit(two), StringComparison.Ordinal);
    }

    [Fact]
    public void AParamsCollectionTheRuntimeBinderCannotExpandIsBuiltInsideTheClass()
    {
        var box = Box(out _, out _);
        var list = new AbstractType("IReadOnlyList<>", "System.Collections.Generic", new Scope(null), null, null);
        var count = DeclarationFragments.Method(box, "Count", shape.Integer);
        count.ParametersList.Add(new Parameter("items", new ConstructedType(list, [shape.Integer])) { IsFlattened = true });
        var call = Call(View(box), count, [HandBuiltModel.Literal(shape.Integer), HandBuiltModel.Literal(shape.Integer)]);
        var none = Call(View(box), count, []);
        using var relays = UnknownLocationRelays.Enter([call, none]);
        var (name, integer) = (UnknownLocationRelays.Of(call)?.Name, TypeNameEmitter.Emit(shape.Integer));

        Assert.NotNull(name);
        Assert.StartsWith($"view.{name}(({integer}[])[", BodyEmitter.Render(call, new DiagnosticBag()), StringComparison.Ordinal);
        Assert.Equal($"view.{name}(({integer}[])[])", BodyEmitter.Render(none, new DiagnosticBag()));
        Assert.EndsWith($"{name}(object items) => this.Count([.. (System.Array.ConvertAll(({integer}[])items, __part0 => __part0))]);", Emit(box), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "(object)(held)")]
    [InlineData(false, "held")]
    public void AViewPassedBesideAParamsCollectionIsCastWhereTheRuntimeBinderCannotExpandIt(bool isList, string passed)
    {
        var list = new AbstractType("IReadOnlyList<>", "System.Collections.Generic", new Scope(null), null, null);
        var tool = shape.Fragment.Class("Tool");
        var count = DeclarationFragments.Method(tool, "Count", shape.Integer);
        count.ParametersList.AddRange(
            [
                new Parameter("held", View(Box(out _, out _))),
                new Parameter("items", isList ? new ConstructedType(list, [shape.Integer]) : SizedSequenceTypes.ArrayOf(shape.Integer, null)) { IsFlattened = true },
            ]);
        var call = Call(tool, count, [Local("held", count.ParametersList[0].Type), Local("one", shape.Integer), Local("two", shape.Integer)]);

        Assert.Equal($"view.Count({passed}, one, two)", BodyEmitter.Render(call, new DiagnosticBag()));
    }

    [Fact]
    public void AParamsArrayTheClosingDoesNotTypeIsLeftToTheRuntimeBinder()
    {
        var box = Box(out _, out _);
        var count = DeclarationFragments.Method(box, "Count", shape.Integer);
        count.ParametersList.Add(new Parameter("items", SizedSequenceTypes.ArrayOf(shape.Integer, null)) { IsFlattened = true });
        using var relays = UnknownLocationRelays.Enter([Call(View(box), count, [HandBuiltModel.Literal(shape.Integer)])]);

        Assert.Empty(Emit(box));
    }

    [Theory]
    [InlineData(false, "return await ")]
    [InlineData(true, "await ")]
    public void AnAsyncMemberIsLentACellTypedByTheClosing(bool yieldsNothing, string completing)
    {
        var tasks = new LifetimeFragments();
        var box = Box(out var element, out _);
        var bump = new Method(
            "BumpLater", tasks.TaskOf(yieldsNothing ? tasks.Void : shape.Integer), [Lent("item", element)],
            new MemberModifiers { IsAsync = true, Accessibility = Accessibility.Public })
        {
            DeclaringType = box,
            Body = HandBuiltModel.Block(),
        };
        using var relays = UnknownLocationRelays.Enter([Call(View(box), bump)]);
        var (held, cell) = (IdentifierSpelling.Generated("__held", "item"), $"System.Runtime.CompilerServices.StrongBox<{element.Name}>");

        var written = Emit(box);

        Assert.StartsWith("public async ", written, StringComparison.Ordinal);
        Assert.Contains("(System.Runtime.CompilerServices.StrongBox<object> item)", written, StringComparison.Ordinal);
        Assert.Contains($"var {held} = typeof({element.Name}) == typeof(object) ? ({cell})(object)item : new {cell}(({element.Name})item.Value);", written, StringComparison.Ordinal);
        Assert.Contains($" {completing}this.BumpLater({held});", written, StringComparison.Ordinal);
        Assert.Contains($"if (!ReferenceEquals({held}, item) && ", written, StringComparison.Ordinal);
        Assert.Contains($"{{ item.Value = {held}.Value; }}", written, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a deriving class", "Go", 1, true)]
    [InlineData("a deriving class", "Other", 1, false)]
    [InlineData("a deriving class", "Go", 2, false)]
    [InlineData("an unrelated class", "Go", 1, false)]
    [InlineData("the viewed class", "Go", 1, false)]
    public void ACallAnOverloadOfADerivingClassCouldAnswerNamesTheMemberItSelects(string declaring, string name, int taken, bool relayed)
    {
        var box = Box(out _, out _);
        var go = Taking(box, "Go", UnknownType.Instance);
        var derived = shape.Fragment.Class("Derived");
        derived.BaseType = View(box);
        var rival = declaring switch
        {
            "a deriving class" => derived,
            "the viewed class" => box,
            _ => shape.Fragment.Class("Other"),
        };
        _ = Taking(rival, name, [.. Enumerable.Repeat(shape.Integer, taken)]);
        var bounded = DeclarationFragments.Parameter(derived, derived.Scope, "K");
        bounded.ConstraintsList.Add(new TypeConstraint(View(box)));
        var calls = new[] { View(box), (IMistType)bounded }.Select(receiver => Call(receiver, go, [HandBuiltModel.Literal(shape.Integer, 5L)])).ToList();
        using var relays = UnknownLocationRelays.Enter(calls, classes: [box, derived, rival]);

        var written = calls.ConvertAll(call => BodyEmitter.Render(call, new DiagnosticBag()));
        var called = UnknownLocationRelays.Of(calls[0])?.Name;

        Assert.Equal(relayed, called is not null);
        Assert.All(written, call => Assert.Equal($"view.{called ?? "Go"}(5)", call));
        Assert.Equal(relayed ? $"public {TypeNameEmitter.Emit(shape.Integer)} {called}(object item0) => this.Go(item0);" : "", Emit(box));
    }

    private string Carrier()
    {
        var writer = new CSharpWriter();
        UnionCarrierEmitter.Emit("Entered", new UnionType([shape.Integer, shape.Text]), new Dictionary<string, UnionType>(), writer);
        return writer.ToString();
    }

    private string Relayed(out TypeParameter element, out string held)
    {
        var box = Box(out element, out var bump);
        held = IdentifierSpelling.Generated("__held", "item");
        using var relays = UnknownLocationRelays.Enter([Call(View(box), bump)]);
        return Emit(box);
    }

    private ClassType Box(out TypeParameter element, out Method bump)
    {
        var box = shape.Fragment.Class("Box");
        element = DeclarationFragments.Parameter(box, box.Scope, "T");
        bump = DeclarationFragments.Method(box, "Bump", shape.Integer);
        bump.ParametersList.Add(Lent("item", element));
        return box;
    }

    private static ConstructedType View(ClassType type)
    {
        return new ConstructedType(type, [UnknownType.Instance]);
    }

    private static Parameter Lent(string name, IMistType type)
    {
        return new Parameter(name, type, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref));
    }

    private Method Look(ClassType box, TypeParameter element)
    {
        var look = DeclarationFragments.Method(box, "Look", shape.Integer);
        look.ParametersList.AddRange([new Parameter("item", element), new Parameter("count", shape.Integer)]);
        return look;
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }

    private Method Taking(ClassType declaring, string name, params IMistType[] types)
    {
        var method = DeclarationFragments.Method(declaring, name, shape.Integer);
        method.ParametersList.AddRange(types.Select((type, i) => new Parameter($"item{i}", type)));
        return method;
    }

    private InvocationExpression Call(IMistType receiver, Method method)
    {
        return Call(receiver, method, [Local("lent", UnknownType.Instance)]);
    }

    private InvocationExpression Call(IMistType receiver, Method method, Expression[] arguments, IMistType? closing = null)
    {
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), Local("view", receiver), method.Name, shape.Integer);
        return new InvocationExpression(HandBuiltModel.Node(), callee, arguments, shape.Integer, method, parameterTypes: null) { DefaultClosing = closing };
    }

    private static string Emit(ClassType type)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var emitted = false;
        UnknownLocationRelays.Emit(type, writer, diagnostics, ref emitted);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().Trim();
    }
}