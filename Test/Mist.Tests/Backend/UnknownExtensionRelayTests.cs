using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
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
public sealed class UnknownExtensionRelayTests
{
    private readonly QualifiedFixture shape = new();
    private readonly ClassType box;
    private readonly ExtensionBlock block;
    private readonly TypeParameter element;

    public UnknownExtensionRelayTests()
    {
        box = shape.Fragment.Class("Box");
        _ = DeclarationFragments.Parameter(box, box.Scope, "V");
        block = new ExtensionBlock("self", "Probe", new Scope(null), new ExtensionBlockDeclarationNode { Members = [] }) { CarrierName = "BoxExtensions" };
        element = new TypeParameter("T", 0, block.Scope, null);
        block.TypeParametersList.Add(element);
        block.ResolvedReceiverType = new ConstructedType(box, [element]);
    }

    [Fact]
    public void AnExtensionOfAViewIsClosedByTheObjectBehindIt()
    {
        var call = Call(Declare("Two", new Parameter("item", element)), Held());
        using var relays = UnknownLocationRelays.Enter([call]);

        var name = UnknownLocationRelays.Of(call)?.Name;

        Assert.NotNull(name);
        Assert.Equal($"Probe.BoxExtensions.{name}(view, held)", Render(call));
        Assert.Equal($"internal static {Integer} {name}<T>({TypeNameEmitter.Emit(block.ResolvedReceiverType!)} self, object item) => Two<T>(self, (T)item);", Emit());
    }

    [Fact]
    public void AParameterTheReceiverDoesNotCloseIsStatedBeforeTheReceiver()
    {
        var method = Declare("With");
        var written = new TypeParameter("U", 0, block.Scope, null) { DeclaringMethod = method };
        method.TypeParametersList.Add(written);
        var call = Call(method, [shape.Text]);
        using var relays = UnknownLocationRelays.Enter([call]);

        Assert.EndsWith($"(default(System.Runtime.CompilerServices.StrongBox<{TypeNameEmitter.Emit(shape.Text)}>)!, view)", Render(call), StringComparison.Ordinal);
        Assert.Contains("<T, U>(System.Runtime.CompilerServices.StrongBox<U> ", Emit(), StringComparison.Ordinal);
        Assert.EndsWith("=> With<T, U>(self);", Emit(), StringComparison.Ordinal);
    }

    [Fact]
    public void AnExtensionPropertyOfAViewIsReadThroughTheSameRelay()
    {
        var property = new Property("Size", shape.Integer, default) { Getter = new PropertyAccessor { ExpressionBody = HandBuiltModel.Literal(shape.Integer, 1) } };
        block.PropertiesList.Add(property);
        var read = new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), Local("view", View()), property, block.CarrierName, shape.Integer) { Block = block, BlockClosing = Closing() };
        using var relays = UnknownLocationRelays.Enter([read]);

        Assert.Matches("^Probe[.]BoxExtensions[.]__get_Size_lent.*[(]view[)]$", Render(read));
        Assert.EndsWith("=> get_Size<T>(self);", Emit(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void AnAbstractExtendedThroughAViewIsInferredOnlyWhereTheClassFillsItOnce(int closings, bool inferred)
    {
        box.BaseAbstractTypes.Add(new ConstructedType(shape.Contract, [box.TypeParametersList[0]]));
        if(closings == 2)
        {
            box.BaseAbstractTypes.Add(shape.OfText);
        }

        block.ResolvedReceiverType = new ConstructedType(shape.Contract, [element]);
        var call = Call(Declare("Two"));
        using var relays = UnknownLocationRelays.Enter([call]);

        Assert.Equal(inferred, UnknownLocationRelays.Of(call) is not null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAbstractIsClosedByTheClassOfTheViewBecauseTheObjectMayCloseItTwice(bool nested)
    {
        var own = box.TypeParametersList[0];
        box.BaseAbstractTypes.Add(new ConstructedType(shape.Contract, [nested ? new ConstructedType(box, [own]) : own]));
        block.ResolvedReceiverType = new ConstructedType(shape.Contract, [element]);
        var call = Call(Declare("Two"));
        using var relays = UnknownLocationRelays.Enter([call]);

        var name = UnknownLocationRelays.Of(call)?.Name;

        const string closed = "Refusal.Box<__viewedλV>";
        Assert.NotNull(name);
        Assert.Equal($"internal static {Integer} {name}<__viewedλV>({closed} self) => Two<{(nested ? closed : "__viewedλV")}>(self);", Emit());
    }

    [Fact]
    public void AnAbstractClosedByAViewReadsTheWitnessTheClassKeeps()
    {
        box.BaseAbstractTypes.Add(new ConstructedType(shape.Contract, [box.TypeParametersList[0]]));
        block.ResolvedReceiverType = new ConstructedType(shape.Contract, [element]);
        var call = Call(Declare("Two"));
        using var witnesses = ClosingWitnesses.Enter([element, box.TypeParametersList[0]]);
        using var relays = UnknownLocationRelays.Enter([call]);

        Assert.EndsWith("=> Two<__viewedλV>(self, self.__closing_V);", Emit(), StringComparison.Ordinal);
    }

    [Fact]
    public void EachViewedClassThatClosesTheAbstractHasARelayOfItsOwn()
    {
        var other = shape.Fragment.Class("Other");
        _ = DeclarationFragments.Parameter(other, other.Scope, "W");
        box.BaseAbstractTypes.Add(new ConstructedType(shape.Contract, [box.TypeParametersList[0]]));
        other.BaseAbstractTypes.Add(new ConstructedType(shape.Contract, [other.TypeParametersList[0]]));
        block.ResolvedReceiverType = new ConstructedType(shape.Contract, [element]);
        var method = Declare("Two");
        InvocationExpression[] calls = [Call(method), Call(method, receiver: new ConstructedType(other, [UnknownType.Instance]))];
        using var relays = UnknownLocationRelays.Enter(calls);

        Assert.Equal(2, calls.Select(call => UnknownLocationRelays.Of(call)?.Name).OfType<string>().Distinct().Count());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AClassTheCarrierCannotNameHoldsTheRelayItself(bool copied)
    {
        var view = HeldByTheClass(copied);
        var method = Declare("With");
        var written = new TypeParameter("V", 0, block.Scope, null) { DeclaringMethod = method };
        method.TypeParametersList.Add(written);
        var call = Call(method, null, view, [shape.Text]);
        using var copies = UnionSpecialization.Enter(shape.Fragment.Built.Model, new DiagnosticBag());
        using var relays = UnknownLocationRelays.Enter([call]);

        var name = UnknownLocationRelays.Of(call)?.Name;

        const string stated = "System.Runtime.CompilerServices.StrongBox";
        Assert.Equal(copied, UnionSpecialization.Specializes(box));
        Assert.NotNull(name);
        Assert.Equal($"view.{name}(default({stated}<{TypeNameEmitter.Emit(shape.Text)}>)!)", Render(call));
        Assert.Empty(Emit());
        Assert.Equal($"internal {Integer} {name}<__viewedλV>({stated}<__viewedλV> __statedλV) => Probe.BoxExtensions.With<{(copied ? Integer : "V")}, __viewedλV>(this);",
            EmitIn(box, copied ? shape.Interner.GetOrCreateConstructedType(box, [shape.Integer]) : null));
    }

    [Fact]
    public void AClassThatHoldsTheRelayReadsItsOwnWitness()
    {
        var call = Call(Declare("Two"), receiver: HeldByTheClass(copied: false));
        using var witnesses = ClosingWitnesses.Enter([element, box.TypeParametersList[0]]);
        using var relays = UnknownLocationRelays.Enter([call]);

        Assert.EndsWith("=> Probe.BoxExtensions.Two<V>(this, this.__closing_V);", EmitIn(box, instance: null), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnObjectThatClosesTheAbstractAgainRunsTheRelayOfTheViewedClass(bool copied)
    {
        var view = HeldByTheClass(copied);
        var derived = shape.Fragment.Class("Derived");
        derived.BaseType = view;
        derived.BaseAbstractTypes.Add(shape.OfText);
        _ = shape.Fragment.Built.Model.RegisterType(derived);
        var call = Call(Declare("Two"), receiver: view);
        using var copies = UnionSpecialization.Enter(shape.Fragment.Built.Model, new DiagnosticBag());
        using var relays = UnknownLocationRelays.Enter([call]);

        Assert.Same(box, UnknownLocationRelays.Of(call)?.Owner);
        Assert.DoesNotContain(shape.Contract.Name, EmitIn(box, copied ? view : null), StringComparison.Ordinal);
        Assert.Empty(EmitIn(derived, instance: null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADotNetClassTheCarrierCannotNameIsReadThroughTheAbstractOnlyWhereNothingDerivesFromIt(bool isSealed)
    {
        var view = HeldByTheClass(copied: false);
        box.Assembly = new MistAssembly("System.Runtime", MistAssemblyKind.Ambient);
        box.Modifiers = box.Modifiers with { IsSealed = isSealed };
        var call = Call(Declare("Two"), receiver: view);
        using var relays = UnknownLocationRelays.Enter([call]);

        Assert.Equal(isSealed ? $"internal static {Integer} {UnknownLocationRelays.Of(call)?.Name}<T>({TypeNameEmitter.Emit(block.ResolvedReceiverType!)} self) => Two<T>(self);" : "", Emit());
        Assert.Empty(EmitIn(box, instance: null));
    }

    [Fact]
    public void AKnownClosingKeepsTheCallAsItIs()
    {
        var call = Call(Declare("Two"), closed: shape.Text);
        using var relays = UnknownLocationRelays.Enter([call]);

        Assert.Null(UnknownLocationRelays.Of(call));
        Assert.Empty(Emit());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnExtensionOfAnAbsentableViewIsCalledOnItsCarrier(bool viewed)
    {
        IMistType closed = viewed ? UnknownType.Instance : shape.Text;
        var optional = new UnionType([new ConstructedType(box, [closed]), shape.Fragment.Built.Type("Void")]);

        Assert.Equal(viewed, BodyEmitter.NeedsConditionalBranch(Call(Declare("Two"), closed: closed, receiver: optional)));
    }

    [Fact]
    public void AReceiverCSharpBindsAtRunTimeIsNotMarkedAsAnExtension()
    {
        block.TypeParametersList.Clear();
        block.ResolvedReceiverType = View();
        block.MethodsList.Add(new Method("Two", shape.Integer, [], default) { DeclaringBlock = block, Body = HandBuiltModel.Block() });
        var (writer, emitted) = (new CSharpWriter(), false);

        ExtensionBlockEmitter.Emit(block, writer, new DiagnosticBag(), ref emitted);

        Assert.Contains("Two(dynamic self)", writer.ToString(), StringComparison.Ordinal);
    }

    private ConstructedType HeldByTheClass(bool copied)
    {
        var (own, built) = (box.TypeParametersList[0], shape.Fragment.Built);
        box.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        box.Modifiers = box.Modifiers with { Accessibility = copied ? Accessibility.Public : Accessibility.Private };
        box.BaseAbstractTypes.Add(new ConstructedType(shape.Contract, [own]));
        block.ResolvedReceiverType = new ConstructedType(shape.Contract, [element]);
        _ = built.Model.RegisterType(box);
        if(copied)
        {
            _ = built.Interner.GetOrCreateUnionType([own, shape.Text]);
            _ = built.Interner.GetOrCreateConstructedType(box, [shape.Integer]);
        }

        return built.Interner.GetOrCreateConstructedType(box, [UnknownType.Instance]);
    }

    private static string EmitIn(ClassType type, ConstructedType? instance)
    {
        var (writer, emitted) = (new CSharpWriter(), false);
        using var specializing = instance is null ? null : TypeEmitter.Specializing(instance);
        UnknownLocationRelays.Emit(type, writer, new DiagnosticBag(), ref emitted);
        return writer.ToString().Trim();
    }

    private string Integer => TypeNameEmitter.Emit(shape.Integer);

    private ConstructedType View()
    {
        return new ConstructedType(box, [UnknownType.Instance]);
    }

    private TypeSubstitution Closing(IMistType? closed = null)
    {
        return TypeSubstitution.ForParameters([element], [closed ?? UnknownType.Instance]);
    }

    private Method Declare(string name, params Parameter[] parameters)
    {
        var method = new Method(name, shape.Integer, [.. parameters], default) { DeclaringBlock = block };
        block.MethodsList.Add(method);
        return method;
    }

    private InvocationExpression Call(Method declared, params Expression[] arguments)
    {
        return Call(declared, null, null, null, arguments);
    }

    private InvocationExpression Call(Method declared, IReadOnlyList<IMistType> written)
    {
        return Call(declared, null, null, written);
    }

    private InvocationExpression Call(Method declared, IMistType? closed = null, IMistType? receiver = null, IReadOnlyList<IMistType>? written = null, params Expression[] arguments)
    {
        var method = ExtensionSpecialization.Close(declared, block, [closed ?? UnknownType.Instance], shape.Fragment.Built.Interner);
        var access = new MemberAccessExpression(HandBuiltModel.Node(), Local("view", receiver ?? new ConstructedType(box, [closed ?? UnknownType.Instance])), method.Name,
            shape.Integer, written, isConditional: receiver is UnionType);
        return new InvocationExpression(HandBuiltModel.Node(), access, arguments, shape.Integer, method, [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    private static LocalReferenceExpression Held()
    {
        return Local("held", UnknownType.Instance);
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }

    private static string Render(Expression expression)
    {
        return BodyEmitter.Render(expression, new DiagnosticBag());
    }

    private string Emit()
    {
        var writer = new CSharpWriter();
        UnknownLocationRelays.Emit(block, writer, new DiagnosticBag());
        return writer.ToString().Trim();
    }
}