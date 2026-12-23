using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnknownReadonlyLocationTests
{
    private const string Access = "System.Runtime.CompilerServices.Unsafe";

    private readonly QualifiedFixture shape = new();
    private readonly ClassType box;
    private readonly TypeParameter element;

    public UnknownReadonlyLocationTests()
    {
        box = shape.Fragment.Class("Box");
        element = DeclarationFragments.Parameter(box, box.Scope, "T");
    }

    [Fact]
    public void AReadonlyLocationPassedThroughAReceiverClosedWithUnknownIsPassedAsRef()
    {
        var call = Call(Local("view", View()), Look(shape.Integer), Local("lent", shape.Integer));

        Assert.Equal($"view.Look(ref {Access}.AsRef<{TypeNameEmitter.Emit(shape.Integer)}>(in lent))", Render(call));
    }

    [Fact]
    public void AReadonlyLocationPassedThroughAKnownReceiverKeepsItsKeyword()
    {
        var known = new ConstructedType(box, [shape.Text]);

        Assert.Equal("known.Look(in lent)", Render(Call(Local("known", known), Look(shape.Integer), Local("lent", shape.Integer))));
    }

    [Fact]
    public void AnArgumentTheRuntimeBinderWouldReadIsCastBesideAReadonlyLocation()
    {
        var take = Look(shape.Integer);
        take.ParametersList.Insert(0, new Parameter("held", View()));
        var call = Call(Local("known", shape.Fragment.Class("Known")), take, Local("view", View()), Local("lent", shape.Integer));

        Assert.Equal("known.Look((object)(view), in lent)", Render(call));
    }

    [Fact]
    public void AReadonlyLocationTypedByTheClosingIsLentThroughARelayThatStoresNothingBack()
    {
        var call = Call(Local("view", View()), Look(element), Local("lent", UnknownType.Instance));
        using var relays = UnknownLocationRelays.Enter([call]);
        var name = UnknownLocationRelays.Of(call)?.Name;
        var held = IdentifierSpelling.Generated("__held", "item");

        var written = Emit();

        Assert.Equal($"view.{name}(ref {Access}.AsRef<object>(in lent))", Render(call));
        Assert.StartsWith($"public {TypeNameEmitter.Emit(shape.Integer)} {name}(ref readonly object item)", written, StringComparison.Ordinal);
        Assert.Contains($"var {held} = ({element.Name})item;", written, StringComparison.Ordinal);
        Assert.Contains(
            $"return this.Look(new MistGenericReadonlyLoan<{element.Name}>(in (typeof({element.Name}) == typeof(object) "
            + $"? ref {Access}.As<object, {element.Name}>(ref {Access}.AsRef(in item)) : ref {held})));", written, StringComparison.Ordinal);
        Assert.DoesNotContain("finally", written, StringComparison.Ordinal);
    }

    [Fact]
    public void AReadonlyArrayOfTheClosingIsEnteredElementByElement()
    {
        var call = Call(Local("view", View()), Look(SizedSequenceTypes.ArrayOf(element, null)), Local("lent", SizedSequenceTypes.ArrayOf(UnknownType.Instance, null)));
        using var relays = UnknownLocationRelays.Enter([call]);

        var written = Emit();

        Assert.Contains("(ref readonly object[] item)", written, StringComparison.Ordinal);
        Assert.Contains($"MistUnknown.Enter<object[], {element.Name}[]>(item, ", written, StringComparison.Ordinal);
    }

    private Method Look(IMistType type)
    {
        var look = DeclarationFragments.Method(box, "Look", shape.Integer);
        look.ParametersList.Add(new Parameter("item", type, new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In)));
        return look;
    }

    private ConstructedType View()
    {
        return new ConstructedType(box, [UnknownType.Instance]);
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }

    private InvocationExpression Call(Expression receiver, Method method, params Expression[] arguments)
    {
        var closing = TypeSubstitution.Empty.With(element, UnknownType.Instance);
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, shape.Integer);
        return new InvocationExpression(HandBuiltModel.Node(), callee, arguments, shape.Integer, method, method.ParametersList.ConvertAll(parameter => closing.Apply(parameter.Type, shape.Interner)));
    }

    private static string Render(Expression expression)
    {
        return BodyEmitter.Render(expression, new DiagnosticBag());
    }

    private string Emit()
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var emitted = false;
        UnknownLocationRelays.Emit(box, writer, diagnostics, ref emitted);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().Trim();
    }
}