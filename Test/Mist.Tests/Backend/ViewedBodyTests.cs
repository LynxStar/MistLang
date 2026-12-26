using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ViewedBodyTests
{
    private readonly QualifiedFixture shape = new();
    private readonly HandBuiltModel model = new();
    private readonly ClassType box;
    private readonly TypeParameter element;
    private readonly Field stored;

    public ViewedBodyTests()
    {
        box = shape.Fragment.Class("Box");
        box.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        element = DeclarationFragments.Parameter(box, box.Scope, "T");
        stored = new Field("Held", element, default, DeclarationFragments.Public) { DeclaringType = box };
        box.FieldsList.Add(stored);
    }

    [Fact]
    public void AValueTheObjectDoesNotHoldRunsTheBodyClosedWithUnknown()
    {
        var (look, call) = Look(item => new ReturnStatement(Text(new FieldReferenceExpression(HandBuiltModel.Node(), stored), item), shape.Text));
        using var bodies = ViewedBodies.Enter([call], model.Interner);
        using var relays = UnknownLocationRelays.Enter([call]);
        var copy = ViewedBodies.Of(look);

        var written = Emit(relay: true);

        Assert.NotNull(copy);
        Assert.Contains($"if (!(MistUnknown.Fits<T>(item))) {{ return {copy.Name}(this, item); }}", written, StringComparison.Ordinal);
        Assert.Contains("return this.Look((T)item);", written, StringComparison.Ordinal);
        Assert.All(copy.ParametersList, parameter => Assert.DoesNotContain(element, ProgramModel.Construction.Binding.TypeParameterOccurrences.In(parameter.Type)));
    }

    [Fact]
    public void AForwarderOfTheNominalBaseSendsTheValueToTheSameBody()
    {
        var (look, call) = Look(item => new ReturnStatement(Text(item), shape.Text));
        using var bodies = ViewedBodies.Enter([call], model.Interner);
        var forwarded = new Dictionary<MemberType, IReadOnlyList<Forwarded>>(ReferenceEqualityComparer.Instance) { [box] = [new Forwarded(look, null)] };
        using var bases = SlotBases.Enter([box], [], forwarded: forwarded);

        Assert.Contains(
            $"ǀCall_Look(object item) {{ if (!(MistUnknown.Fits<T>(item))) {{ return {ViewedBodies.Of(look)!.Name}(this, item); }} return this.Look((T)item); }}",
            Emit(relay: false), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AVoidRelayForwardsTheTaskOnlyWhenItsBodyIsPromoted(bool isStatic, bool promoted)
    {
        var (look, call) = VoidLook(isStatic);
        if(promoted)
        {
            model.Model.TaskDrops.RecordDrop(look);
        }

        using var bodies = ViewedBodies.Enter([call], model.Interner);
        using var promotion = AsyncPromotion.Enter(model.Model);
        using var relays = UnknownLocationRelays.Enter([call]);
        var copy = ViewedBodies.Of(look);
        var written = Emit(relay: true, (ClassType)look.DeclaringType!);
        var arguments = isStatic ? "view, item" : "this, item";
        var original = isStatic ? "Look<U>(view, (U)item);" : "this.Look((T)item);";

        Assert.NotNull(copy);
        Assert.Equal(promoted, AsyncPromotion.IsPromoted(copy));
        Assert.Contains(promoted ? $"{{ return {copy.Name}({arguments}); }}" : $"{{ {copy.Name}({arguments}); return; }}", written, StringComparison.Ordinal);
        Assert.Contains(promoted ? $"return {original}" : $"\n    {original}", written, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AVoidNominalForwarderForwardsTheTaskOnlyWhenItsBodyIsPromoted(bool promoted)
    {
        var (look, call) = VoidLook(isStatic: false);
        if(promoted)
        {
            model.Model.TaskDrops.RecordDrop(look);
        }

        using var bodies = ViewedBodies.Enter([call], model.Interner);
        using var promotion = AsyncPromotion.Enter(model.Model);
        var forwarded = new Dictionary<MemberType, IReadOnlyList<Forwarded>>(ReferenceEqualityComparer.Instance) { [box] = [new Forwarded(look, null)] };
        using var bases = SlotBases.Enter([box], [], forwarded: forwarded);

        Assert.Contains(promoted
            ? $"{{ return {ViewedBodies.Of(look)!.Name}(this, item); }} return this.Look((T)item); }}"
            : $"{{ {ViewedBodies.Of(look)!.Name}(this, item); return; }} this.Look((T)item); }}",
            Emit(relay: false), StringComparison.Ordinal);
    }

    [Fact]
    public void ABodyThatStoresTheValueInTheObjectKeepsTheCast()
    {
        var (look, call) = Look(item => new ExpressionStatement(
            new AssignmentExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), stored), item, element)));
        using var bodies = ViewedBodies.Enter([call], model.Interner);
        using var relays = UnknownLocationRelays.Enter([call]);

        Assert.Null(ViewedBodies.Of(look));
        Assert.EndsWith("=> this.Look((T)item);", Emit(relay: true), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATypedArgumentKeepsItsTypeForTheRuntimeBinderEvenWhenTheBodyHasACopy(bool isStatic)
    {
        var (look, unknownCall) = VoidLook(isStatic);
        var arguments = unknownCall.Arguments.ToArray();
        arguments[^1] = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("number", shape.Integer));
        var typedCall = new InvocationExpression(HandBuiltModel.Node(), unknownCall.Receiver, arguments, look.ReturnType, look, parameterTypes: null);
        using var bodies = ViewedBodies.Enter([unknownCall, typedCall], model.Interner);
        using var relays = UnknownLocationRelays.Enter([unknownCall, typedCall]);

        Assert.NotNull(ViewedBodies.Of(look));
        Assert.True(UnknownLocationRelays.Of(unknownCall)!.Lends(look.ParametersList[^1]));
        Assert.False(UnknownLocationRelays.Of(typedCall)?.Lends(look.ParametersList[^1]) ?? false);
        if(isStatic)
        {
            var written = Emit(relay: true, (ClassType)look.DeclaringType!);
            Assert.Contains("<U>(", written, StringComparison.Ordinal);
            Assert.Contains("U item)", written, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ALentUnknownArgumentKeepsTheTypedArgumentInTheSameCallTyped()
    {
        var (look, original) = Look(item => new ReturnStatement(Text(item), shape.Text));
        var other = new Parameter("other", element);
        look.ParametersList.Add(other);
        var number = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("number", shape.Integer));
        var call = new InvocationExpression(HandBuiltModel.Node(), original.Receiver, [number, original.Arguments[0]], look.ReturnType, look, parameterTypes: null);
        using var bodies = ViewedBodies.Enter([call], model.Interner);
        using var relays = UnknownLocationRelays.Enter([call]);

        Assert.NotNull(ViewedBodies.Of(look));
        Assert.Equal([other], UnknownLocationRelays.Of(call)!.Lent.Select(lent => lent.Parameter));
        Assert.Contains("(T item, object other)", Emit(relay: true), StringComparison.Ordinal);
    }

    [Fact]
    public void ACallOnAKnownClosingAddsNoBody()
    {
        var (look, _) = Look(item => new ReturnStatement(Text(item), shape.Text));
        using var bodies = ViewedBodies.Enter([Call(look, shape.Text)], model.Interner);

        Assert.Null(ViewedBodies.Of(look));
        Assert.Equal([look], box.MethodsList);
    }

    [Fact]
    public void TheDeclarationKeepsNoCopyOnceTheProgramIsWritten()
    {
        var (look, call) = Look(item => new ReturnStatement(Text(item), shape.Text));

        using(ViewedBodies.Enter([call], model.Interner))
        {
            Assert.Equal(2, box.MethodsList.Count);
        }

        Assert.Equal([look], box.MethodsList);
    }

    private (Method Look, InvocationExpression Call) Look(Func<Expression, Statement> body)
    {
        var parameter = new Parameter("item", element);
        var item = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(parameter.Name, element) { Parameter = parameter });
        var look = new Method("Look", shape.Text, [parameter], DeclarationFragments.Public)
        {
            DeclaringType = box,
            Body = HandBuiltModel.Block(body(item)),
        };
        box.MethodsList.Add(look);
        return (look, Call(look, UnknownType.Instance));
    }

    private InvocationExpression Call(Method method, IMistType closing)
    {
        var view = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("view", new ConstructedType(box, [closing])));
        var value = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", closing));
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), view, method.Name, method.ReturnType);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [value], method.ReturnType, method, parameterTypes: null);
    }

    private (Method Look, InvocationExpression Call) VoidLook(bool isStatic)
    {
        var owner = isStatic ? shape.Fragment.Class("Host") : box;
        owner.Assembly = box.Assembly;
        var look = new Method("Look", model.Type("Void"), [], DeclarationFragments.Public with { IsStatic = isStatic })
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(),
        };
        var type = isStatic ? DeclarationFragments.Parameter(look, owner.Scope, "U") : element;
        var parameter = new Parameter("item", type);
        if(isStatic)
        {
            look.ParametersList.Add(new Parameter("view", new ConstructedType(box, [type])));
        }

        look.ParametersList.Add(parameter);
        owner.MethodsList.Add(look);
        _ = model.Model.RegisterType(model.Type("Task<>"));
        if(!isStatic)
        {
            return (look, Call(look, UnknownType.Instance));
        }

        var callee = new MethodReferenceExpression(HandBuiltModel.Node(), look, [UnknownType.Instance]);
        var view = HandBuiltModel.Literal(new ConstructedType(box, [UnknownType.Instance]));
        return (look, new InvocationExpression(HandBuiltModel.Node(), callee, [view, HandBuiltModel.Literal(UnknownType.Instance)], look.ReturnType, look, parameterTypes: null));
    }

    private InterpolatedStringExpression Text(params Expression[] holes)
    {
        return new InterpolatedStringExpression(HandBuiltModel.Node(), [.. holes.Select(hole => new InterpolatedStringHole(hole))], shape.Text);
    }

    private string Emit(bool relay, ClassType? owner = null)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var emitted = false;
        if(relay)
        {
            UnknownLocationRelays.Emit(owner ?? box, writer, diagnostics, ref emitted);
        }
        else
        {
            SlotBaseEmitter.EmitAnswers(box, writer, diagnostics, ref emitted);
        }

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().Trim();
    }
}