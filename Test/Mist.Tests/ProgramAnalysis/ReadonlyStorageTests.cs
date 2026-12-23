using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ReadonlyStorageTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly CloneDerivation clones;
    private readonly StructType point;
    private readonly Field x;
    private readonly ClassType holder;
    private readonly Field fixedPoint;
    private readonly Field live;

    public ReadonlyStorageTests()
    {
        point = new StructType("Point", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsOwned = true } };
        x = Hold(point, "X", f.Int32);
        holder = Class("Holder", new MemberModifiers { IsOwned = true });
        fixedPoint = new Field("Fixed", point, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = true }) { DeclaringType = holder };
        holder.FieldsList.Add(fixedPoint);
        live = Hold(holder, "Live", point);
        clones = f.Clones();
    }

    [Fact]
    public void AReadonlyRefLocalIsReadonlyReference()
    {
        var view = new LocalVariable("v", f.Int32) { IsRef = true, IsReadonly = true };

        Assert.Equal("MIST0208", ReadonlyStorage.Of(Ref(view), member: null, clones)?.Descriptor.Number.Value);
    }

    [Fact]
    public void AReadonlyRefLeaseOfAnOwnedValueIsReadonlyStorage()
    {
        var lease = new LocalVariable("e", f.Engine) { IsRef = true, IsReadonly = true };

        Assert.Equal("MIST0208", ReadonlyStorage.Of(Ref(lease), member: null, clones)?.Descriptor.Number.Value);
    }

    [Fact]
    public void AFieldOfAReadonlyStructLocalIsReadonly()
    {
        var p = new LocalVariable("p", point) { IsReadonly = true };
        var hit = ReadonlyStorage.Of(Access(Ref(p), x), member: null, clones);

        Assert.Equal("MIST0207", hit?.Descriptor.Number.Value);
        Assert.Equal("p", hit?.Name);
    }

    [Fact]
    public void AFieldOfAWritableStructLocalIsWritable()
    {
        var p = new LocalVariable("p", point);

        Assert.Null(ReadonlyStorage.Of(Access(Ref(p), x), member: null, clones));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadonlyStorageCarriesThroughTupleElementsAndStructFields(bool named)
    {
        var tuple = Tuple(point, f.Int32);
        var namedTuple = new NamedTupleType(tuple, ["First", null]);
        var pair = new LocalVariable("pair", named ? namedTuple : tuple) { IsReadonly = true };
        var element = named ? namedTuple.Fields.Single(field => field.Name == "First") : tuple.PositionalFields[0];

        var hit = ReadonlyStorage.Of(Access(Access(Ref(pair), element), x), member: null, clones);

        Assert.Equal("MIST0207", hit?.Descriptor.Number.Value);
        Assert.Equal("pair", hit?.Name);
    }

    [Fact]
    public void AClassFieldStaysWritableThroughAReadonlyTupleElement()
    {
        var tuple = Tuple(holder, f.Int32);
        var pair = new LocalVariable("pair", tuple) { IsReadonly = true };

        Assert.Null(ReadonlyStorage.Of(Access(Access(Ref(pair), tuple.PositionalFields[0]), live), member: null, clones));
    }

    [Fact]
    public void AFieldUnderAReadonlyStructFieldIsReadonlyOutsideConstruction()
    {
        var self = This(holder);
        var method = new Method("Set", f.Void, [], DeclarationFragments.Public) { DeclaringType = holder };
        var constructor = new Constructor("Holder", holder, [], DeclarationFragments.Public) { DeclaringType = holder };

        Assert.Equal("MIST0262", ReadonlyStorage.Of(Access(Access(self, fixedPoint), x), method, clones)?.Descriptor.Number.Value);
        Assert.Null(ReadonlyStorage.Of(Access(Access(This(holder), fixedPoint), x), constructor, clones));
        Assert.Null(ReadonlyStorage.Of(Access(Access(This(holder), live), x), method, clones));
    }

    [Fact]
    public void AFieldOfAClassHeldByAReadonlyReferenceIsWritable()
    {
        var view = new LocalVariable("v", holder) { IsRef = true, IsReadonly = true };

        Assert.Null(ReadonlyStorage.Of(Access(Ref(view), live), member: null, clones));
    }

    [Fact]
    public void AClassesThisIsAReadonlyReceiver()
    {
        var hit = ReadonlyStorage.Of(This(holder), member: null, clones);

        Assert.Equal("MIST0207", hit?.Descriptor.Number.Value);
        Assert.Equal("receiver", hit?.Kind);
    }

    [Fact]
    public void AnIterationVariableIsAReadonlyLocalAndAFieldOfItsClassIsWritable()
    {
        var item = new LocalVariable("item", holder) { IsReadonly = true };

        Assert.Equal("MIST0207", ReadonlyStorage.Of(Ref(item), member: null, clones)?.Descriptor.Number.Value);
        Assert.Null(ReadonlyStorage.Of(Access(Ref(item), live), member: null, clones));
    }

    [Fact]
    public void AFieldTwoStructsDeepUnderAReadonlyFieldIsReadonly()
    {
        var segment = new StructType("Segment", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsOwned = true } };
        var inner = Hold(segment, "Inner", point);
        var fixedSegment = new Field("Span", segment, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = true }) { DeclaringType = holder };
        holder.FieldsList.Add(fixedSegment);
        var method = new Method("Set", f.Void, [], DeclarationFragments.Public) { DeclaringType = holder };

        Assert.Equal("MIST0262", ReadonlyStorage.Of(Access(Access(Access(This(holder), fixedSegment), inner), x), method, clones)?.Descriptor.Number.Value);
    }

    [Theory]
    [InlineData("method", "this", true)]
    [InlineData("method", "bare", true)]
    [InlineData("method", "another instance", true)]
    [InlineData("constructor", "this", false)]
    [InlineData("constructor", "bare", false)]
    [InlineData("constructor", "another instance", true)]
    [InlineData("static constructor", "bare", true)]
    [InlineData("constructor of another type", "another instance", true)]
    [InlineData("nested function", "this", true)]
    public void AReadonlyPropertyIsSetOnlyOnThisInAConstructorOfItsType(string member, string receiver, bool refused)
    {
        var score = Settable("Score", DeclarationFragments.Public with { IsReadonly = true }, new PropertyAccessor { IsAuto = true });

        Assert.Equal(refused, ReadonlyStorage.SetsOutsideConstruction(score, SetTarget(score, receiver), Within(member)));
    }

    [Theory]
    [InlineData("static constructor", false)]
    [InlineData("constructor", true)]
    [InlineData("method", true)]
    public void AStaticReadonlyPropertyIsSetOnlyInTheStaticConstructorOfItsType(string member, bool refused)
    {
        var total = Settable("Total", DeclarationFragments.Public with { IsReadonly = true, IsStatic = true }, new PropertyAccessor { IsAuto = true });

        Assert.Equal(refused, ReadonlyStorage.SetsOutsideConstruction(total, SetTarget(total, "bare"), Within(member)));
    }

    [Theory]
    [InlineData("writable")]
    [InlineData("get-only")]
    [InlineData("init")]
    [InlineData("setter stating its own promise")]
    public void APropertyWithoutAReadonlySetterIsNotHeldToConstruction(string declared)
    {
        var isReadonly = DeclarationFragments.Public with { IsReadonly = true };
        var property = declared switch
        {
            "writable" => Settable("Level", DeclarationFragments.Public, new PropertyAccessor { IsAuto = true }),
            "get-only" => Settable("Level", isReadonly, null),
            "init" => Settable("Level", isReadonly, new PropertyAccessor { IsAuto = true, IsInit = true }),
            _ => Settable("Level", isReadonly, new PropertyAccessor { IsAuto = true, OwnModifiers = DeclarationFragments.Public with { IsLocal = true } }),
        };

        Assert.False(ReadonlyStorage.SetsOutsideConstruction(property, SetTarget(property, "another instance"), Within("method")));
    }

    [Theory]
    [InlineData("readonly struct", "another instance", "method", true)]
    [InlineData("readonly struct", "this", "method", true)]
    [InlineData("readonly struct", "bare", "method", true)]
    [InlineData("readonly struct", "this", "constructor", false)]
    [InlineData("readonly struct", "bare", "constructor", false)]
    [InlineData("readonly struct", "another instance", "constructor", true)]
    [InlineData("closed readonly struct", "another instance", "method", true)]
    [InlineData("struct", "another instance", "method", false)]
    [InlineData("readonly class", "another instance", "method", false)]
    [InlineData("base of a readonly struct", "another instance", "method", false)]
    [InlineData("struct derived from a readonly struct", "another instance", "method", false)]
    public void AReadonlyStructsInheritedFieldAndAutomaticPropertyAreSetOnlyInItsConstructor(string kind, string receiver, string member, bool refused)
    {
        ConcreteType parent = kind == "readonly class" ? Class("Loose", DeclarationFragments.Public) : HandBuiltModel.Struct("Loose");
        ConcreteType middle = kind == "readonly class" ? Class("Tight", DeclarationFragments.Public) : HandBuiltModel.Struct("Tight");
        middle.BaseType = parent;
        middle.Modifiers = DeclarationFragments.Public with { IsReadonly = kind != "struct" };
        var amount = Hold(parent, "Amount", f.Int32);
        var score = new Property("Score", f.Int32, DeclarationFragments.Public) { Getter = new PropertyAccessor { IsAuto = true }, Setter = new PropertyAccessor { IsAuto = true }, DeclaringType = parent };
        var low = HandBuiltModel.Struct("Low");
        low.BaseType = middle;
        IMistType held = kind switch
        {
            "base of a readonly struct" => parent,
            "struct derived from a readonly struct" => low,
            "closed readonly struct" => new ConstructedType(middle, [f.Int32]),
            _ => middle,
        };
        Expression instance = receiver == "this" ? This(middle) : Ref(new LocalVariable("other", held));
        Expression field = receiver == "bare" ? new FieldReferenceExpression(HandBuiltModel.Node(), amount) : Access(instance, amount);
        Expression property = receiver == "bare" ? new PropertyReferenceExpression(HandBuiltModel.Node(), score)
            : new MemberAccessExpression(HandBuiltModel.Node(), instance, score.Name, score.Type, member: new PropertyResult(score, parent, []));
        Method within = member == "constructor" ? new Constructor(middle.Name, middle, [], DeclarationFragments.Public) { DeclaringType = middle }
            : new Method("Reset", f.Void, [], DeclarationFragments.Public) { DeclaringType = middle };

        Assert.Equal(refused ? "MIST0262" : null, ReadonlyStorage.Of(field, within, clones)?.Descriptor.Number.Value);
        Assert.Equal(refused, ReadonlyStorage.SetsOutsideConstruction(score, property, within));
    }

    private Property Settable(string name, MemberModifiers modifiers, PropertyAccessor? setter)
    {
        return new Property(name, f.Int32, modifiers) { Getter = new PropertyAccessor { IsAuto = true }, Setter = setter, DeclaringType = holder };
    }

    private Expression SetTarget(Property property, string receiver)
    {
        if(receiver == "bare")
        {
            return new PropertyReferenceExpression(HandBuiltModel.Node(), property);
        }

        Expression instance = receiver == "this" ? This(holder) : Ref(new LocalVariable("other", holder));
        return new MemberAccessExpression(HandBuiltModel.Node(), instance, property.Name, property.Type, member: new PropertyResult(property, holder, []));
    }

    private object? Within(string member)
    {
        return member switch
        {
            "method" => new Method("Reset", f.Void, [], DeclarationFragments.Public) { DeclaringType = holder },
            "constructor" => new Constructor("Holder", holder, [], DeclarationFragments.Public) { DeclaringType = holder },
            "static constructor" => new Constructor("Holder", holder, [], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = holder },
            "constructor of another type" => new Constructor("Point", point, [], DeclarationFragments.Public) { DeclaringType = point },
            _ => null,
        };
    }

    private static ThisExpression This(ConcreteType type)
    {
        return new ThisExpression(HandBuiltModel.Node(), type);
    }
}