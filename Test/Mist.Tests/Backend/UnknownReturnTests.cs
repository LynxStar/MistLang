using Mist.Backends.CSharpTranspiler.Emitter;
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
public sealed class UnknownReturnTests
{
    private readonly QualifiedFixture shape = new();
    private readonly ClassType box;
    private readonly TypeParameter element;

    public UnknownReturnTests()
    {
        box = shape.Fragment.Class("Box");
        element = DeclarationFragments.Parameter(box, box.Scope, "T");
    }

    [Theory]
    [InlineData(false, "MistLocation")]
    [InlineData(true, "MistReadonlyLocation")]
    public void ALocationIsAnsweredAsADelegateTheCallerInvokes(bool isReadonly, string runtime)
    {
        var call = Call(Declare(shape.Integer, [new Parameter("at", shape.Integer)], isReadonly), HandBuiltModel.Literal(shape.Integer));
        using var relays = UnknownLocationRelays.Enter([call]);
        var (name, integer) = (UnknownLocationRelays.Of(call)?.Name, TypeNameEmitter.Emit(shape.Integer));
        var written = Render(call);

        Assert.StartsWith($"(({runtime}<{integer}>)view.{name}(", written, StringComparison.Ordinal);
        Assert.EndsWith("))()", written, StringComparison.Ordinal);
        Assert.Equal($"public object {name}({integer} at) => ({runtime}<{integer}>)(() => ref this.Slot(at));", Emit());
    }

    [Fact]
    public void AValueHeldAsUnknownEntersTheClosingOfAMemberThatReturnsALocation()
    {
        var call = Call(Declare(shape.Integer, [new Parameter("key", element)]), Local("held", UnknownType.Instance));
        using var relays = UnknownLocationRelays.Enter([call]);

        Assert.Contains($"(object key) => (MistLocation<{TypeNameEmitter.Emit(shape.Integer)}>)(() => ref this.Slot(({element.Name})key));", Emit(), StringComparison.Ordinal);
    }

    [Fact]
    public void ALocationTypedByTheClosingIsAnsweredByValue()
    {
        var call = Call(Declare(element, []));
        using var relays = UnknownLocationRelays.Enter([call]);
        var name = UnknownLocationRelays.Of(call)?.Name;

        Assert.Equal($"view.{name}()", Render(call));
        Assert.Equal($"public object {name}() => this.Slot();", Emit());
    }

    [Fact]
    public void AMemberWhoseByRefParameterNoClosureCanHoldAnswersTheValue()
    {
        var located = new Parameter("at", shape.Integer, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref));
        using var relays = UnknownLocationRelays.Enter([Call(Declare(shape.Integer, [located]), Local("count", shape.Integer))]);

        Assert.EndsWith(" => this.Slot(ref at);", Emit(), StringComparison.Ordinal);
    }

    [Fact]
    public void APropertyThatReturnsALocationIsReadThroughARelay()
    {
        var integer = TypeNameEmitter.Emit(shape.Integer);
        var place = new Property("Place", shape.Integer, Returning(isReadonly: false)) { DeclaringType = box, Getter = new PropertyAccessor { Body = HandBuiltModel.Block() } };
        box.PropertiesList.Add(place);
        var read = new MemberAccessExpression(HandBuiltModel.Node(), View(), "Place", shape.Integer, member: new PropertyResult(place, box, []));
        using var relays = UnknownAccessorRelays.Enter([read]);
        var name = UnknownAccessorRelays.Of(read)?.Name;

        Assert.Equal($"((MistLocation<{integer}>)view.{name}())()", Render(read));
        Assert.Equal($"internal object {name}() => (MistLocation<{integer}>)(() => ref this.Place);", EmitAccessors());
    }

    [Fact]
    public void AnIndexerThatReturnsALocationKeepsAnIndexOfItsOwnType()
    {
        var integer = TypeNameEmitter.Emit(shape.Integer);
        var indexer = new Indexer(shape.Integer, [new Parameter("at", shape.Integer)], Returning(isReadonly: false)) { DeclaringType = box, Getter = new PropertyAccessor { Body = HandBuiltModel.Block() } };
        box.IndexersList.Add(indexer);
        var read = new IndexExpression(HandBuiltModel.Node(), View(), Local("at", shape.Integer), shape.Integer) { Indexer = indexer, ParameterType = shape.Integer };
        using var relays = UnknownAccessorRelays.Enter([read]);
        var name = UnknownAccessorRelays.Of(read)?.Name;
        var written = EmitAccessors();

        Assert.Equal($"((MistLocation<{integer}>)view.{name}(at))()", Render(read));
        Assert.StartsWith($"internal object {name}({integer} index)", written, StringComparison.Ordinal);
        Assert.Contains($"return (MistLocation<{integer}>)(() => ref this[entered]);", written, StringComparison.Ordinal);
    }

    private static MemberModifiers Returning(bool isReadonly)
    {
        return new MemberModifiers { Accessibility = Accessibility.Public, IsRef = true, ReturnsReadonlyRef = isReadonly };
    }

    private Method Declare(IMistType returns, List<Parameter> parameters, bool isReadonly = false)
    {
        var method = new Method("Slot", returns, parameters, Returning(isReadonly)) { DeclaringType = box, Body = HandBuiltModel.Block() };
        box.MethodsList.Add(method);
        return method;
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }

    private LocalReferenceExpression View()
    {
        return Local("view", new ConstructedType(box, [UnknownType.Instance]));
    }

    private InvocationExpression Call(Method method, params Expression[] arguments)
    {
        var type = method.ReturnType is TypeParameter ? UnknownType.Instance : method.ReturnType;
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), View(), method.Name, type);
        return new InvocationExpression(HandBuiltModel.Node(), callee, arguments, type, method, parameterTypes: null);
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

    private string EmitAccessors()
    {
        var writer = new CSharpWriter();
        var emitted = false;
        UnknownAccessorRelays.Emit(box, writer, ref emitted);
        return writer.ToString().Trim();
    }
}