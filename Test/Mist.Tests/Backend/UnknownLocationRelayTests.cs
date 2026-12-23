using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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

        var name = UnknownLocationRelays.Name(View(box), bump);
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

        Assert.Null(UnknownLocationRelays.Name(View(box), bump));
    }

    [Fact]
    public void ADefaultTheClassClosesWithUnknownHasNoRelay()
    {
        shape.Slot.ParametersList.Add(Lent("item", shape.Slot.ReturnType));
        var two = shape.Fragment.Class("Two");
        _ = DeclarationFragments.Parameter(two, two.Scope, "S");
        two.BaseAbstractTypes.Add(new ConstructedType(shape.Contract, [UnknownType.Instance]));
        using var relays = UnknownLocationRelays.Enter([Call(View(two), shape.Slot)]);

        Assert.Null(UnknownLocationRelays.Name(View(two), shape.Slot));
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

        Assert.Null(UnknownLocationRelays.Name(known, bump));
        Assert.Null(UnknownLocationRelays.Name(View(box), tally));
        Assert.Empty(Emit(box));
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

    private InvocationExpression Call(IMistType receiver, Method method)
    {
        var view = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("view", receiver));
        var item = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("lent", UnknownType.Instance));
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), view, method.Name, shape.Integer);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [item], shape.Integer, method, parameterTypes: null);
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