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

    private InterpolatedStringExpression Text(params Expression[] holes)
    {
        return new InterpolatedStringExpression(HandBuiltModel.Node(), [.. holes.Select(hole => new InterpolatedStringHole(hole))], shape.Text);
    }

    private string Emit(bool relay)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var emitted = false;
        if(relay)
        {
            UnknownLocationRelays.Emit(box, writer, diagnostics, ref emitted);
        }
        else
        {
            SlotBaseEmitter.EmitAnswers(box, writer, diagnostics, ref emitted);
        }

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().Trim();
    }
}