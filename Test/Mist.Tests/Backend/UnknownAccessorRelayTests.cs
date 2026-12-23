using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnknownAccessorRelayTests
{
    private readonly QualifiedFixture shape = new();
    private readonly ClassType box;
    private readonly TypeParameter element;

    public UnknownAccessorRelayTests()
    {
        box = shape.Fragment.Class("Box");
        element = DeclarationFragments.Parameter(box, box.Scope, "T");
    }

    [Fact]
    public void AnIndexHeldAsUnknownEntersTheClosingInsideTheClass()
    {
        var read = Read(Declare(element), Held());
        using var relays = UnknownAccessorRelays.Enter([read]);

        var name = UnknownAccessorRelays.Of(read)?.Name;
        var written = Emit();

        Assert.NotNull(name);
        Assert.Equal($"view.{name}(held).Value", Render(read));
        Assert.Contains($"object {name}(object index)", written, StringComparison.Ordinal);
        Assert.Contains($"var entered = ({element.Name})index;", written, StringComparison.Ordinal);
        Assert.Contains($"new MistElement<{TypeNameEmitter.Emit(shape.Integer)}>(() => this[entered], value => this[entered] = value);", written, StringComparison.Ordinal);
    }

    [Fact]
    public void AnIndexerWithoutASetterIsRelayedForReadingOnly()
    {
        using var relays = UnknownAccessorRelays.Enter([Read(Declare(element, writes: false), Held())]);

        Assert.Contains("(() => this[entered], null!);", Emit(), StringComparison.Ordinal);
    }

    [Fact]
    public void AnIndexHeldAsUnknownInsideATupleIsEnteredOneElementAtATime()
    {
        var pair = new TupleLiteralExpression(HandBuiltModel.Node(), [Held(), HandBuiltModel.Literal(shape.Integer)], [null, null], new TupleType([UnknownType.Instance, shape.Integer]));
        var read = Read(Declare(new TupleType([element, shape.Integer])), pair);
        using var relays = UnknownAccessorRelays.Enter([read]);
        var integer = TypeNameEmitter.Emit(shape.Integer);

        Assert.Contains($"((object, {integer}))((held, ", Render(read), StringComparison.Ordinal);
        Assert.Contains($"var entered = MistUnknown.Enter<(object, {integer}), ({element.Name}, {integer})>(index, ", Emit(), StringComparison.Ordinal);
    }

    [Fact]
    public void AnIndexOfAStaticTypeOrAnIndexerTheClosingDoesNotTypeIsLeftToTheRuntimeBinder()
    {
        var typed = Read(Declare(element), new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("text", shape.Text)));
        var plain = Read(Declare(UnknownType.Instance), Held());
        using var relays = UnknownAccessorRelays.Enter([typed, plain]);

        Assert.Equal("view[text]", Render(typed));
        Assert.Equal("view[held]", Render(plain));
        Assert.Empty(Emit());
    }

    private Indexer Declare(IMistType key, bool writes = true)
    {
        var accessor = new PropertyAccessor { Body = HandBuiltModel.Block() };
        var indexer = new Indexer(shape.Integer, [new Parameter("key", key)], DeclarationFragments.Public)
        {
            DeclaringType = box,
            Getter = accessor,
            Setter = writes ? accessor : null,
        };
        box.IndexersList.Add(indexer);
        return indexer;
    }

    private IndexExpression Read(Indexer indexer, Expression index)
    {
        var closing = TypeSubstitution.Empty.With(element, UnknownType.Instance);
        var view = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("view", new ConstructedType(box, [UnknownType.Instance])));
        return new IndexExpression(HandBuiltModel.Node(), view, index, shape.Integer)
        {
            Indexer = indexer,
            ParameterType = closing.Apply(indexer.ParametersList[0].Type, shape.Interner),
        };
    }

    private static LocalReferenceExpression Held()
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", UnknownType.Instance));
    }

    private static string Render(Expression expression)
    {
        return BodyEmitter.Render(expression, new DiagnosticBag());
    }

    private string Emit()
    {
        var writer = new CSharpWriter();
        var emitted = false;
        UnknownAccessorRelays.Emit(box, writer, ref emitted);
        return writer.ToString().Trim();
    }
}