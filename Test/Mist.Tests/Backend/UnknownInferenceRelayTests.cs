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
    [InlineData(false)]
    [InlineData(true)]
    public void ADefaultIsRelayedOnTheTypeThatInheritsIt(bool isStruct)
    {
        var (kit, use) = Default();
        ConcreteType hammer = isStruct ? shape.Fragment.Struct("Hammer") : shape.Fragment.Class("Hammer");
        hammer.BaseAbstractTypes.Add(kit);
        var call = Member(hammer, use, Local("view", View(box)), Local("held", UnknownType.Instance));
        using var relays = UnknownLocationRelays.Enter([call]);

        var name = UnknownLocationRelays.Of(call)?.Name;

        Assert.NotNull(name);
        Assert.Equal($"holder.{name}(view, held)", BodyEmitter.Render(call, new DiagnosticBag()));
        Assert.EndsWith(" => this.Use<T>(view, (T)item);", Emit(hammer), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADefaultCalledThroughAViewOrATypeParameterIsAnsweredByTheObject(bool isView)
    {
        var use = Default(shape.Contract);
        var pal = shape.Fragment.Class("Pal");
        var held = DeclarationFragments.Parameter(pal, pal.Scope, "S");
        var closing = new ConstructedType(shape.Contract, [held]);
        pal.BaseAbstractTypes.Add(closing);
        var bounded = new TypeParameter("H", 0, tool.Scope, null);
        bounded.ConstraintsList.Add(new TypeConstraint(new ConstructedType(pal, [shape.Integer])));
        var call = Member(isView ? View(pal) : bounded, use, Local("view", View(box)), Local("held", UnknownType.Instance));
        using var relays = UnknownLocationRelays.Enter([call]);

        Assert.EndsWith($" => (({TypeNameEmitter.Emit(closing)})this).Use<T>(view, (T)item);", Emit(pal), StringComparison.Ordinal);
    }

    [Fact]
    public void AClassCallingItsInheritedDefaultByNameNamesItsOwnRelay()
    {
        var (kit, use) = Default();
        var hammer = shape.Fragment.Class("Hammer");
        hammer.BaseAbstractTypes.Add(kit);
        var callee = new MethodReferenceExpression(HandBuiltModel.Node(), use, [UnknownType.Instance]);
        var call = new InvocationExpression(HandBuiltModel.Node(), callee, [Local("view", View(box)), Local("held", UnknownType.Instance)], shape.Integer, use, parameterTypes: null);
        using var relays = UnknownLocationRelays.Enter([call], new Dictionary<object, ClassType> { [call] = hammer });

        Assert.Equal($"this.{UnknownLocationRelays.Of(call)?.Name}(view, held)", BodyEmitter.Render(call, new DiagnosticBag()));
        Assert.EndsWith(" => this.Use<T>(view, (T)item);", Emit(hammer), StringComparison.Ordinal);
    }

    [Fact]
    public void ADefaultSelectedAtOneClosingIsRelayedThroughThatClosing()
    {
        var use = Default(shape.Contract);
        var hammer = shape.Fragment.Class("Hammer");
        hammer.BaseAbstractTypes.AddRange([shape.OfInt, shape.OfText]);
        var call = new InvocationExpression(
            HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), Local("holder", hammer), use.Name, shape.Integer, [UnknownType.Instance]),
            [Local("view", View(box)), Local("held", UnknownType.Instance)], shape.Integer, use, parameterTypes: null)
        { DefaultClosing = shape.OfText };
        using var relays = UnknownLocationRelays.Enter([call]);

        Assert.EndsWith($" => (({TypeNameEmitter.Emit(shape.OfText)})this).Use<T>(view, (T)item);", Emit(hammer), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("class", true)]
    [InlineData("struct", true)]
    [InlineData("view", true)]
    [InlineData("view", false)]
    public void ARelayedDefaultRenamesItsOwnParameterWhereTheInheritingTypeHasOneOfThatName(string receiver, bool isInferred)
    {
        var use = Default(shape.Contract);
        use.TypeParametersList[0].DeclaringMethod = use;
        use.ParametersList.Add(new Parameter("mine", shape.Contract.TypeParametersList[0]));
        ConcreteType hammer = receiver == "struct" ? shape.Fragment.Struct("Hammer") : shape.Fragment.Class("Hammer");
        var held = DeclarationFragments.Parameter(hammer, hammer.Scope, "T");
        var closing = new ConstructedType(shape.Contract, [held]);
        hammer.BaseAbstractTypes.Add(closing);
        var isView = receiver == "view";
        IMistType closed = isView ? UnknownType.Instance : shape.Integer;
        IMistType given = isInferred ? UnknownType.Instance : shape.Integer;
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), Local("holder", new ConstructedType(hammer, [closed])), use.Name, shape.Integer, [given]);
        var call = new InvocationExpression(
            HandBuiltModel.Node(), callee, [Local("view", new ConstructedType(box, [given])), Local("held", given), Local("own", closed)], shape.Integer, use, parameterTypes: null);
        using var relays = UnknownLocationRelays.Enter([call]);

        var own = IdentifierSpelling.Generated("T", "own");
        var taken = TypeNameEmitter.Emit(new ConstructedType(box, [held])).Replace("<T>", $"<{own}>", StringComparison.Ordinal);
        var target = isView ? $"(({TypeNameEmitter.Emit(closing)})this)" : "this";
        var (item, entered) = isInferred ? ("object", $"({own})item") : (own, "item");
        var (mine, forwarded) = isView ? ("object", "(T)mine") : ("T", "mine");

        Assert.Equal(
            $"public {TypeNameEmitter.Emit(shape.Integer)} {UnknownLocationRelays.Of(call)?.Name}<{own}>({taken} view, {item} item, {mine} mine) => {target}.Use<{own}>(view, {entered}, {forwarded});",
            Emit(hammer));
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

    private (AbstractType Kit, Method Use) Default()
    {
        var kit = shape.Fragment.Abstract("Kit");
        return (kit, Default(kit));
    }

    private Method Default(AbstractType owner)
    {
        var use = QualifiedFixture.Default(owner, "Use", shape.Integer);
        var taken = DeclarationFragments.Parameter(use, owner.Scope, "T");
        use.ParametersList.AddRange([new Parameter("view", new ConstructedType(box, [taken])), new Parameter("item", taken)]);
        return use;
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