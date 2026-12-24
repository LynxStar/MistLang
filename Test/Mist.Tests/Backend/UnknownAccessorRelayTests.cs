using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AnAccessorThatAwaitsIsReachedThroughARelayThatAnswersItsTask(bool writes, bool onlyReadingAwaits)
    {
        var f = new LifetimeFragments();
        var unit = new CompilationUnit { SourcePath = "box.mist" };
        unit.Types.Add(box);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        f.Model.Model.TaskDrops.RecordDrop(f.Risky);
        var setter = new PropertyAccessor { Body = HandBuiltModel.Block(onlyReadingAwaits ? [] : [LifetimeFragments.Run(f.Call(f.Risky))]) };
        var target = Read(Declare(element, getter: new PropertyAccessor { Body = HandBuiltModel.Block(LifetimeFragments.Return(f.Call(f.Risky))) }, setter: setter), Held());
        Expression use = writes ? new AssignmentExpression(target.Node, target, HandBuiltModel.Literal(shape.Integer, 5), shape.Integer) : target;
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var relays = UnknownAccessorRelays.Enter([target, use]);

        var (used, written) = (Render(use), Emit());
        var name = IdentifierSpelling.Generated("__accessor_lent", "0");

        Assert.Equal(onlyReadingAwaits ? $"view.{name}(held).Value = 5" : $"await view.{name}(held{(writes ? ", 5" : "")})", used);
        _ = Assert.Single(written.Split('\n'), line => line.StartsWith("internal ", StringComparison.Ordinal));
        Assert.Contains(
            onlyReadingAwaits ? "(null!, value => this[entered] = value);"
                : $"Task<{TypeNameEmitter.Emit(shape.Integer)}> {name}(object index{(writes ? $", {TypeNameEmitter.Emit(shape.Integer)} value" : "")}) => this.__{(writes ? "Set" : "Get")}_Item_0(({element.Name})index{(writes ? ", value" : "")});",
            written, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAssignedValueHeldAsUnknownEntersTheClosingInsideTheClass(bool indexed)
    {
        Expression target = indexed ? Read(Declare(shape.Integer, type: element), HandBuiltModel.Literal(shape.Integer, 1)) : ReadProperty(new PropertyAccessor { Body = HandBuiltModel.Block() });
        var use = Assign(target, Held());
        using var relays = UnknownAccessorRelays.Enter([target, use]);
        var name = IdentifierSpelling.Generated("__accessor_lent", "0");

        Assert.Equal($"view.{name}({(indexed ? "1" : "")}).Value = held", Render(use));
        var place = indexed ? "this[entered]" : "this.Stored";
        Assert.Contains($"new MistElement<object>(() => {place}, value => {place} = ({element.Name})value);", Emit(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAssignedValueHeldAsUnknownEntersTheClosingOfASetterThatAwaits(bool indexed)
    {
        var f = new LifetimeFragments();
        var unit = new CompilationUnit { SourcePath = "box.mist" };
        unit.Types.Add(box);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        f.Model.Model.TaskDrops.RecordDrop(f.Risky);
        var setter = new PropertyAccessor { Body = HandBuiltModel.Block([LifetimeFragments.Run(f.Call(f.Risky))]) };
        Expression target = indexed ? Read(Declare(element, setter: setter, type: element), Held()) : ReadProperty(setter);
        var use = Assign(target, Held());
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var relays = UnknownAccessorRelays.Enter([target, use]);
        var name = IdentifierSpelling.Generated("__accessor_lent", "0");

        Assert.Equal($"await view.{name}({(indexed ? "held, " : "")}held)", Render(use));
        Assert.EndsWith(
            indexed ? $"{name}(object index, object value) => this.__Set_Item_0(({element.Name})index, ({element.Name})value);" : $"{name}(object value) => this.__Set_Stored_0(({element.Name})value);",
            Emit(), StringComparison.Ordinal);
    }

    [Fact]
    public void ACopyClosedWithAUnionEntersTheValueThroughItsCarrier()
    {
        var union = new UnionType([shape.Integer, shape.Text]);
        using var filled = HeldUnions.Enter([element]);
        using var copied = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([element], [union]));

        Assert.Equal($"MistUnion.Enter<{TypeNameEmitter.Emit(union)}>(value)", UnknownEntries.Cast("value", element));
    }

    [Fact]
    public void AnAssignedValueOfAStaticTypeIsLeftToTheRuntimeBinder()
    {
        var target = Read(Declare(shape.Integer, type: element), HandBuiltModel.Literal(shape.Integer, 1));
        var use = Assign(target, new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("text", shape.Text)));
        using var relays = UnknownAccessorRelays.Enter([target, use]);

        Assert.Equal("view[1] = text", Render(use));
        Assert.Empty(Emit());
    }

    private static AssignmentExpression Assign(Expression target, Expression value)
    {
        return new AssignmentExpression(target.Node, target, value, target.Type);
    }

    private MemberAccessExpression ReadProperty(PropertyAccessor setter)
    {
        var property = new Property("Stored", element, DeclarationFragments.Public)
        {
            DeclaringType = box,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block() },
            Setter = setter,
        };
        box.PropertiesList.Add(property);
        return new MemberAccessExpression(HandBuiltModel.Node(), View(), property.Name, UnknownType.Instance, member: new PropertyResult(property, box, []));
    }

    private LocalReferenceExpression View()
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("view", new ConstructedType(box, [UnknownType.Instance])));
    }

    private Indexer Declare(IMistType key, bool writes = true, PropertyAccessor? getter = null, PropertyAccessor? setter = null, IMistType? type = null)
    {
        var accessor = new PropertyAccessor { Body = HandBuiltModel.Block() };
        var indexer = new Indexer(type ?? shape.Integer, [new Parameter("key", key)], DeclarationFragments.Public)
        {
            DeclaringType = box,
            Getter = getter ?? accessor,
            Setter = writes ? setter ?? accessor : null,
        };
        box.IndexersList.Add(indexer);
        return indexer;
    }

    private IndexExpression Read(Indexer indexer, Expression index)
    {
        var closing = TypeSubstitution.Empty.With(element, UnknownType.Instance);
        return new IndexExpression(HandBuiltModel.Node(), View(), index, closing.Apply(indexer.Type, shape.Interner))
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