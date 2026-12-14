using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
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

    [Fact]
    public void AQualifiedAccessInACopyDistinguishesTheAbsorbedClosing()
    {
        var ancestor = Struct("Base<>", "N");
        var outer = Struct("Outer<>", "N");
        var other = Struct("Other<>", "N");
        var five = slots.Closed(ancestor, slots.Literal(5));
        outer.BaseType = five;

        var exact = StaticHolders.MatchCopy(outer, ancestor, ancestor, new ConstructedType(ancestor, [new LiftedType(slots.Int, 5L)]));
        Assert.Same(outer, exact!.Owner);
        Assert.Empty(exact.Comparisons);
        Assert.Null(StaticHolders.MatchCopy(outer, ancestor, ancestor, slots.Closed(ancestor, slots.Literal(6))));
        Assert.Null(StaticHolders.MatchCopy(outer, ancestor, ancestor, slots.Closed(other, slots.Literal(5))));
    }

    [Fact]
    public void AQualifiedAccessInACopyComparesOnlyTheRuntimeSlot()
    {
        var ancestor = Struct("Base<,>", "N");
        var slot = ancestor.TypeParametersList[0];
        ancestor.TypeParametersList.Add(new TypeParameter("T", 1, ancestor.Scope, ancestor));
        var outer = Struct("Outer<>", "M");
        var five = slots.Literal(5);
        var named = slots.Capture(new LocalVariable("n", slots.Int)).Value;
        outer.BaseType = slots.Closed(ancestor, five, slots.Int);
        using var routes = SlotRoutes.Enter([slot]);

        var match = StaticHolders.MatchCopy(outer, ancestor, ancestor, slots.Closed(ancestor, named, slots.Int));

        Assert.Same(outer, match!.Owner);
        Assert.Equal(new StaticHolders.SlotComparison(slot, named, five), Assert.Single(match.Comparisons));
        Assert.Null(StaticHolders.MatchCopy(outer, ancestor, ancestor, slots.Closed(ancestor, named, outer.TypeParametersList[0])));
    }

    [Fact]
    public void AQualifiedAccessThroughAForwardingAncestorUsesTheReceivingStruct()
    {
        var root = Struct("Root<>", "N");
        var middle = Struct("Middle<>", "N");
        var outer = Struct("Outer<>", "N");
        var outerSlot = outer.TypeParametersList[0];
        var middleSlot = middle.TypeParametersList[0];
        middle.BaseType = slots.Closed(root, middleSlot);
        outer.BaseType = slots.Closed(middle, outerSlot);

        Assert.Same(outer, StaticHolders.MatchCopy(outer, middle, root, slots.Closed(root, outerSlot))?.Owner);
        Assert.Same(outer, StaticHolders.MatchCopy(outer, middle, root, outer.BaseType)?.Owner);
        Assert.Null(StaticHolders.MatchCopy(outer, middle, root, slots.Closed(root, middleSlot)));
        Assert.Null(StaticHolders.MatchCopy(outer, root, root, outer.BaseType));
    }

    [Fact]
    public void AQualifiedMethodGroupBindsTheWitnessAtItsClosedType()
    {
        var outer = HandBuiltModel.Struct("Outer<>");
        var parameter = new TypeParameter("T", 0, outer.Scope, outer);
        outer.TypeParametersList.Add(parameter);
        var closing = slots.Closed(outer, slots.Int);

        Assert.Equal("MistClosing<int>", StaticHolders.AbsorbingGroupSlotType(parameter, closing));
        Assert.Equal("MistClosing<T>", StaticHolders.AbsorbingGroupSlotType(parameter, closing: null));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void AnAbsorbedStaticMethodWithABodyEntersTheReceivingHolder(bool isStatic, bool hasBody, bool touchesHolder)
    {
        var ancestor = Struct("Base<>", "N");
        var outer = Struct("Outer<>", "M");
        var method = new Method("Read", slots.Int, [], new MemberModifiers { IsStatic = isStatic })
        {
            DeclaringType = ancestor,
            Body = hasBody ? HandBuiltModel.Block() : null,
        };

        var holder = StaticHolders.MethodEntryHolder(method, outer, outer);

        Assert.Same(touchesHolder ? outer : null, holder);
    }

    [Theory]
    [InlineData("M", false)]
    [InlineData("N", false)]
    [InlineData("M", true)]
    [InlineData("N", true)]
    public void AnAbsorbedStaticUsesTheValueRoutedStructHoldingTheCopy(string name, bool routeAncestor)
    {
        var ancestor = Struct("Ancestor<>", "N");
        var middle = Struct("Middle<>", "K");
        var outer = Struct("Outer<>", name);
        middle.BaseType = slots.Closed(ancestor, slots.Literal(5));
        outer.BaseType = slots.Closed(middle, slots.Literal(7));
        var method = new Method("Read", slots.Int, [], new MemberModifiers { IsStatic = true }) { DeclaringType = ancestor };
        using var routes = SlotRoutes.Enter(routeAncestor ? [ancestor.TypeParametersList[0], outer.TypeParametersList[0]] : [outer.TypeParametersList[0]]);

        Assert.Same(outer, StaticHolders.AbsorbingHolder(method, outer));
        Assert.Null(StaticHolders.AbsorbingHolder(method, middle));
        Assert.Null(StaticHolders.AbsorbingHolder(method, ancestor));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyAnUnqualifiedAbsorbedCallTakesItsHolderFromTheCurrentStruct(bool qualified)
    {
        var ancestor = Struct("Base<>", "N");
        var outer = Struct("Outer<>", "M");
        outer.BaseType = slots.Closed(ancestor, slots.Literal(5));
        var method = new Method("Read", slots.Int, [], new MemberModifiers { IsStatic = true }) { DeclaringType = ancestor };
        var node = HandBuiltModel.Node();
        var explicitOwner = new TypeReferenceExpression(node, slots.Closed(outer, slots.Literal(10)));
        Expression callee = qualified
            ? new MemberAccessExpression(node, explicitOwner, method.Name, slots.Int)
            : new MethodReferenceExpression(node, method);
        var call = new InvocationExpression(node, callee, [], slots.Int, method, null);
        using var routes = SlotRoutes.Enter([outer.TypeParametersList[0]]);

        Assert.Same(qualified ? null : outer, StaticHolders.ImplicitCallHolder(call, outer));
    }

    [Fact]
    public void AClassHolderInterleavesFieldsAndPropertiesBeforeItsConstructor()
    {
        var owner = HandBuiltModel.Class("Storage");
        var integer = new HandBuiltModel().Type("Int32");
        var modifiers = new MemberModifiers { IsStatic = true };
        var first = new Field("First", integer, OwnershipKind.Unrestricted, modifiers) { DeclarationNode = HandBuiltModel.Node(10) };
        var middle = new Property("Middle", integer, modifiers) { DeclarationNode = HandBuiltModel.Node(20) };
        var last = new Field("Last", integer, OwnershipKind.Unrestricted, modifiers) { DeclarationNode = HandBuiltModel.Node(30) };
        var constructor = new Constructor(owner.Name, owner, [], modifiers) { DeclarationNode = HandBuiltModel.Node(5) };

        Assert.Equal([first, middle, last, constructor], StaticHolders.InitializerOrder(null, [first, last], [middle], [constructor]));
    }

    [Fact]
    public void AStructHolderInitializesEachLevelInDeclarationOrderStartingAtTheRoot()
    {
        var root = HandBuiltModel.Struct("Root");
        var middle = HandBuiltModel.Struct("Middle");
        var outer = HandBuiltModel.Struct("Outer");
        var rootProperty = property("RootProperty", root, 120);
        var rootField = field("RootField", root, 130);
        var middleField = field("MiddleField", middle, 70);
        var middleProperty = property("MiddleProperty", middle, 80);
        var outerProperty = property("OuterProperty", outer, 20);
        var outerField = field("OuterField", outer, 30);
        var rootConstructor = constructor(root, 110);
        var middleConstructor = constructor(middle, 75);
        var outerConstructor = constructor(outer, 10);
        var flattened = new FlattenedStruct(
            [flattenedField(rootField, root), flattenedField(middleField, middle), flattenedField(outerField, outer)],
            [],
            [rootProperty, middleProperty, outerProperty])
        {
            Ancestors = [new AbsorbedAncestor(root, root), new AbsorbedAncestor(middle, middle)],
        };

        var ordered = StaticHolders.InitializerOrder(flattened,
            [rootField, middleField, outerField], [rootProperty, middleProperty, outerProperty],
            [outerConstructor, middleConstructor, rootConstructor]);

        Assert.Equal([
            rootProperty, rootField, rootConstructor,
            middleField, middleProperty, middleConstructor,
            outerProperty, outerField, outerConstructor,
        ], ordered);

        static Constructor constructor(StructType declaring, int offset)
        {
            return new Constructor(declaring.Name, declaring, [], new MemberModifiers { IsStatic = true })
            {
                DeclaringType = declaring,
                DeclarationNode = HandBuiltModel.Node(offset),
            };
        }

        Field field(string name, StructType declaring, int offset)
        {
            return new Field(name, slots.Int, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true })
            {
                DeclaringType = declaring,
                DeclarationNode = HandBuiltModel.Node(offset),
            };
        }

        Property property(string name, StructType declaring, int offset)
        {
            return new Property(name, slots.Int, new MemberModifiers { IsStatic = true })
            {
                DeclaringType = declaring,
                DeclarationNode = HandBuiltModel.Node(offset),
            };
        }

        FlattenedField flattenedField(Field declared, StructType declaring)
        {
            return new FlattenedField(declared, slots.Int, Accessibility.Public) { DeclaringStruct = declaring };
        }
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