using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnknownInferenceRelayTests
{
    private readonly QualifiedFixture shape = new();
    private readonly ClassType box;
    private readonly ClassType tool;
    private readonly Method via;
    private readonly TypeParameter element;

    public UnknownInferenceRelayTests()
    {
        box = shape.Fragment.Class("Box");
        _ = DeclarationFragments.Parameter(box, box.Scope, "V");
        tool = shape.Fragment.Class("Tool");
        via = new Method("Via", shape.Integer, [], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = tool, Body = HandBuiltModel.Block() };
        tool.MethodsList.Add(via);
        element = DeclarationFragments.Parameter(via, tool.Scope, "T");
    }

    [Fact]
    public void AClosingAViewHidesIsInferredByARelayThatEntersTheValue()
    {
        via.ParametersList.AddRange([new Parameter("view", new ConstructedType(box, [element])), new Parameter("item", element)]);
        var call = Call([UnknownType.Instance], Local("view", View(box)), Local("held", UnknownType.Instance));
        using var relays = UnknownLocationRelays.Enter([call]);

        var name = UnknownLocationRelays.Of(call)?.Name;

        Assert.NotNull(name);
        Assert.Equal($"{name}(view, held)", BodyEmitter.Render(call, new DiagnosticBag()));
        Assert.Equal($"public static {TypeNameEmitter.Emit(shape.Integer)} {name}<T>({TypeNameEmitter.Emit(new ConstructedType(box, [element]))} view, object item) => Via<T>(view, (T)item);", Emit());
    }

    [Fact]
    public void AParameterNoViewClosesIsStatedByAnArgument()
    {
        _ = DeclarationFragments.Parameter(via, tool.Scope, "U");
        via.ParametersList.Add(new Parameter("view", new ConstructedType(box, [element])));
        var call = Call([UnknownType.Instance, shape.Integer], Local("view", View(box)));
        using var relays = UnknownLocationRelays.Enter([call]);

        Assert.EndsWith($"(default(System.Runtime.CompilerServices.StrongBox<{TypeNameEmitter.Emit(shape.Integer)}>)!, view)", BodyEmitter.Render(call, new DiagnosticBag()), StringComparison.Ordinal);
        Assert.Contains("<T, U>(System.Runtime.CompilerServices.StrongBox<U> ", Emit(), StringComparison.Ordinal);
    }

    [Fact]
    public void AMemberOfAViewThatTakesAnotherViewInfersItAndEntersTheValuesOfBoth()
    {
        var pal = shape.Fragment.Class("Pal");
        var held = DeclarationFragments.Parameter(pal, pal.Scope, "S");
        var mix = DeclarationFragments.Method(pal, "Mix", shape.Integer);
        var other = DeclarationFragments.Parameter(mix, pal.Scope, "U");
        mix.ParametersList.AddRange([new Parameter("item", held), new Parameter("view", new ConstructedType(box, [other])), new Parameter("value", other)]);
        var call = Member(View(pal), mix, Local("mine", UnknownType.Instance), Local("view", View(box)), Local("its", UnknownType.Instance));
        using var relays = UnknownLocationRelays.Enter([call]);

        var name = UnknownLocationRelays.Of(call)?.Name;

        Assert.NotNull(name);
        Assert.Equal($"holder.{name}(mine, view, its)", BodyEmitter.Render(call, new DiagnosticBag()));
        Assert.Equal(
            $"public {TypeNameEmitter.Emit(shape.Integer)} {name}<U>(object item, {TypeNameEmitter.Emit(new ConstructedType(box, [other]))} view, object value) => this.Mix<U>((S)item, view, (U)value);",
            Emit(pal));
    }

    [Theory]
    [InlineData("optional")]
    [InlineData("abstract")]
    [InlineData("bare")]
    [InlineData("known")]
    public void AParameterThatStatesNoClosingLeavesTheCallAsItIs(string form)
    {
        IMistType closed = form == "known" ? shape.Text : UnknownType.Instance;
        var (taken, given) = form switch
        {
            "optional" => (Optional(new ConstructedType(box, [element])), Optional(View(box))),
            "abstract" => (new ConstructedType(shape.Contract, [element]), new ConstructedType(shape.Contract, [closed])),
            "bare" => (element, View(box)),
            _ => ((IMistType)new ConstructedType(box, [element]), (IMistType)new ConstructedType(box, [closed])),
        };
        via.ParametersList.AddRange([new Parameter("view", taken), new Parameter("item", element)]);
        var call = Call([closed], Local("view", given), Local("held", closed));
        using var relays = UnknownLocationRelays.Enter([call]);

        Assert.Null(UnknownLocationRelays.Of(call));
        Assert.Empty(Emit());
    }

    private static ConstructedType View(ClassType type)
    {
        return new ConstructedType(type, [UnknownType.Instance]);
    }

    private UnionType Optional(IMistType type)
    {
        return new UnionType([type, shape.Fragment.Built.Type("Void")]);
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }

    private InvocationExpression Call(IMistType[] closing, params Expression[] arguments)
    {
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), via, closing), arguments, shape.Integer, via, parameterTypes: null);
    }

    private InvocationExpression Member(IMistType receiver, Method method, params Expression[] arguments)
    {
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), Local("holder", receiver), method.Name, shape.Integer, [UnknownType.Instance]);
        return new InvocationExpression(HandBuiltModel.Node(), callee, arguments, shape.Integer, method, parameterTypes: null);
    }

    private string Emit(ConcreteType? type = null)
    {
        var writer = new CSharpWriter();
        var emitted = false;
        UnknownLocationRelays.Emit(type ?? tool, writer, new DiagnosticBag(), ref emitted);
        return writer.ToString().Trim();
    }
}