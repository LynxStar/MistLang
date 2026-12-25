using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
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
    public void AViewWhoseClosingIsInferredKeepsTheCallAtRunTimeBesideAReadonlyLocation()
    {
        var known = shape.Fragment.Class("Known");
        var (take, taken) = Generic(known);
        take.ParametersList.AddRange([new Parameter("held", new ConstructedType(box, [taken])), new Parameter("other", View())]);
        var call = Infer(known, take, Local("lent", shape.Integer), Local("view", View()), Local("second", View()));
        using var relays = UnknownLocationRelays.Enter([call]);
        var name = UnknownLocationRelays.Of(call)?.Name;

        Assert.NotNull(name);
        Assert.Equal($"known.{name}(ref {Access}.AsRef<{TypeNameEmitter.Emit(shape.Integer)}>(in lent), view, second)", Render(call));
        Assert.EndsWith("this.Take<U>(in item, held, (object)other);", Emit(known), StringComparison.Ordinal);
    }

    [Fact]
    public void AnOptionalViewThatStatesNoClosingIsCastToItsParametersTypeBesideAReadonlyLocation()
    {
        var known = shape.Fragment.Class("Known");
        var (take, taken) = Generic(known);
        var absent = shape.Fragment.Built.Type("Void");
        take.ParametersList.Add(new Parameter("held", new UnionType([new ConstructedType(box, [taken]), absent])));
        var call = Infer(known, take, Local("lent", shape.Integer), Local("view", new UnionType([View(), absent])));

        Assert.Equal($"known.Take<object>(in lent, ({TypeNameEmitter.EmitNominal(new UnionType([View(), absent]))})(view))", Render(call));
    }

    [Fact]
    public void AViewLentToAGenericReadonlyParameterIsNotCastBesideALocation()
    {
        var known = shape.Fragment.Class("Known");
        var look = Take(known, element, isAsync: false);
        var forwarded = new MemberAccessExpression(HandBuiltModel.Node(), Local("known", known), look.Name, shape.Integer);
        var call = new InvocationExpression(HandBuiltModel.Node(), forwarded, [Local("view", View()), Local("held", View())], shape.Integer, look, [View(), View()]);

        Assert.Equal("known.Take(new MistGenericReadonlyLoan<dynamic>(in view), (object)(held))", Render(call));
    }

    [Theory]
    [InlineData(true, "item")]
    [InlineData(false, "(object)item")]
    public void AConstructorForwardsALoanOfAViewWithoutACast(bool lends, string expected)
    {
        var modifier = lends ? new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In) : default;
        var constructor = new Constructor(box.Name, box, [new Parameter("item", element, modifier)], DeclarationFragments.Public) { DeclaringType = box };
        using var closing = TypeNameEmitter.Substituting(TypeSubstitution.Empty.With(element, View()));

        Assert.Equal(expected, DynamicOperands.Forwarded(constructor.ParametersList[0], constructor));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAsyncMethodsCellLeavesTheCallToTheRuntimeBinder(bool lendsView)
    {
        var known = shape.Fragment.Class("Known");
        IMistType type = lendsView ? View() : shape.Integer;
        var lender = new LocalVariable("lent", type);
        var call = Call(Local("known", known), Take(known, type, isAsync: true), new LocalReferenceExpression(HandBuiltModel.Node(), lender), Local("held", View()));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitBlock(HandBuiltModel.Block(
            new LocalDeclarationStatement(lender, HandBuiltModel.Literal(type)), new ExpressionStatement(call)), writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains($"StrongBox<{TypeNameEmitter.Emit(type)}>", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("known.Take(lent, held)", writer.ToString(), StringComparison.Ordinal);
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

    private Method Take(ClassType owner, IMistType lent, bool isAsync)
    {
        var take = new Method("Take", shape.Integer,
            [
                new Parameter("item", lent, new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In)),
                new Parameter("held", View()),
            ], DeclarationFragments.Public with { IsAsync = isAsync })
        {
            DeclaringType = owner,
            Body = DeclarationFragments.Returning(HandBuiltModel.Literal(shape.Integer)),
        };
        owner.MethodsList.Add(take);
        return take;
    }

    private (Method Take, TypeParameter Taken) Generic(ClassType owner)
    {
        var take = DeclarationFragments.Method(owner, "Take", shape.Integer);
        take.ParametersList.Add(new Parameter("item", shape.Integer, new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In)));
        return (take, DeclarationFragments.Parameter(take, owner.Scope, "U"));
    }

    private InvocationExpression Infer(ClassType owner, Method method, params Expression[] arguments)
    {
        var closing = TypeSubstitution.ForParameters(method.TypeParametersList, [UnknownType.Instance]);
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), Local("known", owner), method.Name, shape.Integer, [UnknownType.Instance]);
        return new InvocationExpression(HandBuiltModel.Node(), callee, arguments, shape.Integer, method, method.ParametersList.ConvertAll(parameter => closing.Apply(parameter.Type, interner: null)));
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

    private string Emit(ClassType? type = null)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var emitted = false;
        UnknownLocationRelays.Emit(type ?? box, writer, diagnostics, ref emitted);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().Trim();
    }
}