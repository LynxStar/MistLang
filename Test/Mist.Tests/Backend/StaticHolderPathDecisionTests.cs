using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class StaticHolderPathDecisionTests
{
    private readonly HandBuiltSlots slots = new();

    [Theory]
    [InlineData("N", false)]
    [InlineData("M", false)]
    [InlineData("N", true)]
    [InlineData("M", true)]
    public void AnAbsorbedStaticUsesItsDeclaringAncestorsWholeClosingPath(string name, bool chain)
    {
        var ancestor = Struct("Base<>", "N");
        var middle = Struct("Middle<>", "K");
        var outer = Struct("Outer<>", name);
        var closing = slots.Closed(ancestor, slots.Literal(5));
        ConstructedType[] path = chain ? [slots.Closed(middle, outer.TypeParametersList[0]), closing] : [closing];
        var field = new Field("F", slots.Int, OwnershipKind.Unrestricted, default) { DeclaringType = ancestor };
        var property = new Property("P", slots.Int, default);
        var flattened = new FlattenedStruct(
            [new FlattenedField(field, slots.Int, Accessibility.Public) { DeclaringStruct = ancestor, Path = path }], [], [property])
        {
            PropertyPaths = new Dictionary<Property, IReadOnlyList<ConstructedType>> { [property] = path },
        };

        Assert.Same(path, StaticHolders.InheritedPath(flattened, field));
        Assert.Same(path, StaticHolders.InheritedPath(flattened, property));
        Assert.Null(property.DeclaringType);
    }

    [Fact]
    public void AHolderWithoutAnInheritedMemberHasNoInheritedSubstitution()
    {
        var field = new Field("F", slots.Int, OwnershipKind.Unrestricted, default);
        var property = new Property("P", slots.Int, default);
        var flattened = new FlattenedStruct([], [], []);

        Assert.Null(StaticHolders.InheritedPath(null, field));
        Assert.Null(StaticHolders.InheritedPath(null, property));
        Assert.Null(StaticHolders.InheritedPath(flattened, field));
        Assert.Null(StaticHolders.InheritedPath(flattened, property));
    }

    [Theory]
    [InlineData("N", false, false)]
    [InlineData("M", false, false)]
    [InlineData("N", true, false)]
    [InlineData("M", true, false)]
    [InlineData("N", false, true)]
    [InlineData("M", false, true)]
    [InlineData("N", true, true)]
    [InlineData("M", true, true)]
    public void AQualifiedStaticUsesTheClosingOfItsOwner(string name, bool chain, bool isClass)
    {
        var ancestor = Type("Base<>", "N", isClass);
        var middle = Type("Middle<>", "K", isClass);
        var outer = Type("Outer<>", name, isClass);
        var five = slots.Literal(5);
        var closedBase = slots.Closed(ancestor, five);
        middle.BaseType = closedBase;
        outer.BaseType = chain ? slots.Closed(middle, slots.Literal(7)) : closedBase;
        var written = slots.Closed(outer, slots.Literal(15));
        var reference = new TypeReferenceExpression(HandBuiltModel.Node(), written);

        var closing = Assert.IsType<ConstructedType>(BodyEmitter.WrittenClosing(ancestor, reference));

        Assert.Same(ancestor, closing.Definition);
        Assert.Same(five, Assert.Single(closing.TypeArguments));
        Assert.Same(written, BodyEmitter.WrittenClosing(outer, reference));
    }

    private ConcreteType Type(string name, string parameter, bool isClass)
    {
        return (ConcreteType)HandBuiltSlots.Generic(isClass ? HandBuiltModel.Class(name) : HandBuiltModel.Struct(name), parameter, slots.Int);
    }

    private StructType Struct(string name, string parameter)
    {
        return (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct(name), parameter, slots.Int);
    }
}