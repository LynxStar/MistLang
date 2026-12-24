using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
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

    [Theory]
    [InlineData(true, "view.__closing_V")]
    [InlineData(false, "MistClosing<T>.Hidden")]
    public void AWitnessOfAClosingAViewHidesIsReadBehindTheView(bool stored, string witness)
    {
        via.ParametersList.Add(new Parameter("view", new ConstructedType(box, [element])));
        var call = Call([UnknownType.Instance], Local("view", View(box)));
        using var witnesses = ClosingWitnesses.Enter(stored ? [element, box.TypeParametersList[0]] : [element]);
        using var relays = UnknownLocationRelays.Enter([call]);

        var name = UnknownLocationRelays.Of(call)?.Name;

        Assert.NotNull(name);
        Assert.Equal($"{name}(view)", BodyEmitter.Render(call, new DiagnosticBag()));
        Assert.EndsWith($"{name}<T>({TypeNameEmitter.Emit(new ConstructedType(box, [element]))} view) => Via<T>({witness}, view);", Emit(), StringComparison.Ordinal);
    }

    [Fact]
    public void AViewOfAViewKeepsNoWitnessOfTheInnerClosing()
    {
        via.ParametersList.Add(new Parameter("view", new ConstructedType(box, [new ConstructedType(box, [element])])));
        var call = Call([UnknownType.Instance], Local("view", new ConstructedType(box, [View(box)])));
        using var witnesses = ClosingWitnesses.Enter([element, box.TypeParametersList[0]]);
        using var relays = UnknownLocationRelays.Enter([call]);

        Assert.EndsWith("=> Via<T>(MistClosing<T>.Hidden, view);", Emit(), StringComparison.Ordinal);
    }

    [Fact]
    public void AWitnessOfAStatedParameterIsPassedByTheCall()
    {
        var stated = DeclarationFragments.Parameter(via, tool.Scope, "U");
        via.ParametersList.Add(new Parameter("view", new ConstructedType(box, [element])));
        var call = Call([UnknownType.Instance, shape.Integer], Local("view", View(box)));
        using var witnesses = ClosingWitnesses.Enter([element, stated, box.TypeParametersList[0]]);
        using var relays = UnknownLocationRelays.Enter([call]);

        Assert.EndsWith($"MistClosing<{TypeNameEmitter.Emit(shape.Integer)}>.Plain, view)", BodyEmitter.Render(call, new DiagnosticBag()), StringComparison.Ordinal);
        Assert.EndsWith("Via<T, U>(view.__closing_V, __closing_U, view);", Emit(), StringComparison.Ordinal);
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

    private string Emit()
    {
        var writer = new CSharpWriter();
        var emitted = false;
        UnknownLocationRelays.Emit(tool, writer, new DiagnosticBag(), ref emitted);
        return writer.ToString().Trim();
    }
}