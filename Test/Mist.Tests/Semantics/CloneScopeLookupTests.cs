using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class CloneScopeLookupTests
{
    [Fact]
    public void ANonGenericSourcesOwnNameAnswersWithTheClone()
    {
        var source = HandBuiltModel.Class("Tiger");
        var clone = HandBuiltModel.Class("Jaguar");
        var scope = new CloneScope(Declaring(("Tiger", source)), source, new Scope(null)) { Itself = clone };

        Assert.Same(clone, Find(scope, "Tiger"));
    }

    [Fact]
    public void AGenericSourcesOwnNameIsLeftToTheScopeThatDeclaresIt()
    {
        var source = Generic("Box<>", null, "T");
        var clone = Generic("Crate<>", null, "V");
        var scope = new CloneScope(Declaring(("Box<>", source)), source, new Scope(null))
        {
            Itself = new ConstructedType(clone, [clone.TypeParametersList[0]]),
            Arguments = [clone.TypeParametersList[0]],
        };

        Assert.Same(source, Find(scope, "Box<>"));
    }

    [Fact]
    public void EachTypeParameterAnswersTheArgumentAtItsOwnOrdinal()
    {
        var source = Generic("Pair<,>", null, "K", "V");
        var key = HandBuiltModel.Class("Key");
        var value = HandBuiltModel.Class("Value");
        var scope = new CloneScope(new Scope(null), source, new Scope(null)) { Arguments = [key, value] };

        Assert.Same(key, Find(scope, "K"));
        Assert.Same(value, Find(scope, "V"));
    }

    [Fact]
    public void TheParametersOfEveryEnclosingConstructionAnswerTheirArguments()
    {
        var outer = Generic("Outer<>", null, "U");
        var middle = Generic("Middle<>", outer, "W");
        var source = new ClassType("Leaf", "Probe", middle.Scope, middle, null);
        var outerArgument = HandBuiltModel.Class("Int32");
        var middleArgument = HandBuiltModel.Class("String");
        var scope = new CloneScope(new Scope(null), source, new Scope(null))
        {
            Arguments = [],
            Enclosing = new ConstructedType(middle, [middleArgument], new ConstructedType(outer, [outerArgument])),
        };

        Assert.Same(middleArgument, Find(scope, "W"));
        Assert.Same(outerArgument, Find(scope, "U"));
    }

    [Fact]
    public void ASourcesOwnParameterShadowsAnEnclosingOneOfTheSameName()
    {
        var outer = Generic("Outer<>", null, "T");
        var source = Generic("Inner<>", outer, "T");
        var own = HandBuiltModel.Class("Own");
        var scope = new CloneScope(new Scope(null), source, new Scope(null))
        {
            Arguments = [own],
            Enclosing = new ConstructedType(outer, [HandBuiltModel.Class("Enclosing")]),
        };

        Assert.Same(own, Find(scope, "T"));
    }

    [Fact]
    public void TheSourcesNestedTypesAnswerBeforeItsLexicalParent()
    {
        var source = HandBuiltModel.Class("Tree");
        var node = new ClassType("Node", "Probe", source.Scope, source, null);
        source.NestedTypes.Add(node);
        var elsewhere = HandBuiltModel.Class("Elsewhere");
        var parent = Declaring(("Node", HandBuiltModel.Class("Node")), ("Elsewhere", elsewhere));
        var scope = new CloneScope(parent, source, new Scope(null)) { Itself = HandBuiltModel.Class("Forest") };

        Assert.Same(node, Find(scope, "Node"));
        Assert.Same(elsewhere, Find(scope, "Elsewhere"));
    }

    [Fact]
    public void AConstructionAnswersItsParametersAndRoutesWhatItsParentFindsThroughItself()
    {
        var box = Generic("Box<>", null, "T");
        var argument = HandBuiltModel.Class("Int32");
        var construction = new ConstructedType(box, [argument]);
        var field = new Field("value", box.TypeParametersList[0], OwnershipKind.Unrestricted, new MemberModifiers());
        var scope = new ConstructionScope(new Answering(new FieldResult(field, box, [])), construction);

        Assert.Same(argument, Find(scope, "T"));
        var found = Assert.IsType<FieldResult>(scope.Lookup(new LookupRequest("value", MemberVisibility.InstanceAndStatic, null)));
        Assert.Same(field, found.Field);
        Assert.Same(construction, Assert.Single(found.BaseConstructions));
    }

    [Fact]
    public void AnAnswerStandingForAParameterNamesThatParameter()
    {
        var outer = Generic("Outer<>", null, "U");
        var source = Generic("Inner<>", outer, "T");
        var own = HandBuiltModel.Class("Own");
        var clone = new CloneScope(new Scope(null), source, new Scope(null))
        {
            Arguments = [own],
            Enclosing = new ConstructedType(outer, [HandBuiltModel.Class("Enclosing")]),
        };
        var construction = new ConstructionScope(new Scope(null), new ConstructedType(source, [own]));

        Assert.Same(source.TypeParametersList[0], Answer(clone, "T").Slot);
        Assert.Same(outer.TypeParametersList[0], Answer(clone, "U").Slot);
        Assert.Same(source.TypeParametersList[0], Answer(construction, "T").Slot);
    }

    [Fact]
    public void AReceiversOwnParameterIsLeftToTheDeclarationAroundTheBody()
    {
        var box = Generic("Box<>", null, "N");
        var around = HandBuiltModel.Class("Around");
        var scope = new ReceiverScope(new Answering(new TypeResult(around)), new ConstructedType(box, [HandBuiltModel.Class("Int32")]));

        Assert.Same(around, Answer(scope, "N", MemberVisibility.InstanceAndStatic).Type);
    }

    [Theory]
    [InlineData("count")]
    [InlineData("Size")]
    [InlineData("Next")]
    public void AStaticOfATypeAroundTheSourceIsReachedThroughThatTypeAsTheSourceClosesIt(string name)
    {
        var (outer, source) = Enclosed();
        var closing = new ConstructedType(outer, [HandBuiltModel.Class("Int32")]);
        var clone = new CloneScope(outer.Scope, source, new Scope(null)) { Clone = HandBuiltModel.Class("Mine"), Arguments = [], Enclosing = closing };
        var construction = new ConstructionScope(source.Scope, new ConstructedType(source, [], closing));

        Assert.Same(closing, clone.Lookup(Static(name)).Encloser);
        Assert.Same(closing, construction.Lookup(Static(name)).Encloser);
    }

    [Theory]
    [InlineData("Size")]
    [InlineData("Next")]
    public void APropertyOrMethodOfAPlainTypeAroundTheSourceIsReachedThroughThatType(string name)
    {
        var (outer, source) = Enclosed(isGeneric: false);
        var clone = new CloneScope(outer.Scope, source, new Scope(null)) { Clone = HandBuiltModel.Class("Mine"), Arguments = [] };

        Assert.Same(outer, clone.Lookup(Static(name)).Encloser);
    }

    [Fact]
    public void AFieldOfAPlainTypeAroundTheSourceNamesNoEnclosingType()
    {
        var (outer, source) = Enclosed(isGeneric: false);
        var clone = new CloneScope(outer.Scope, source, new Scope(null)) { Clone = HandBuiltModel.Class("Mine"), Arguments = [] };

        Assert.Null(Assert.IsType<FieldResult>(clone.Lookup(Static("count"))).Encloser);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACloneDeclaredInsideTheTypeThatAnswersIsWithinItOnlyWhereTheSourceKeepsItsOwnParameters(bool isOwn)
    {
        var (outer, source) = Enclosed();
        var clone = new CloneScope(outer.Scope, source, new Scope(null))
        {
            Clone = new ClassType("Near", "Probe", outer.Scope, outer, null),
            Arguments = [],
            Enclosing = new ConstructedType(outer, [isOwn ? outer.TypeParametersList[0] : HandBuiltModel.Class("Int32")]),
        };

        Assert.Equal(isOwn, Assert.IsType<FieldResult>(clone.Lookup(Static("count"))).IsWithinEncloser);
    }

    [Fact]
    public void AStaticTheSourceDeclaresHidesTheOneAroundItAndNamesNoEnclosingType()
    {
        var (outer, source) = Enclosed();
        var own = new Field("count", source, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true });
        source.FieldsList.Add(own);
        var scope = new ConstructionScope(source.Scope, new ConstructedType(source, [], new ConstructedType(outer, [HandBuiltModel.Class("Int32")])));

        var found = Assert.IsType<FieldResult>(scope.Lookup(Static("count")));

        Assert.Same(own, found.Field);
        Assert.Null(found.Encloser);
    }

    [Fact]
    public void AConstructionAnswersTheParametersOfTheTypesAroundIt()
    {
        var (outer, source) = Enclosed();
        var argument = HandBuiltModel.Class("Int32");
        var scope = new ConstructionScope(new Scope(null), new ConstructedType(source, [], new ConstructedType(outer, [argument])));

        Assert.Same(argument, Find(scope, "T"));
    }

    [Fact]
    public void ThroughPrependsTheConstructionToFieldAndPropertyPaths()
    {
        var (construction, inherited) = Constructions();
        var holder = HandBuiltModel.Class("Holder");
        var field = new FieldResult(
            new Field("count", holder, OwnershipKind.Unrestricted, new MemberModifiers()), holder, [inherited]);
        var property = new PropertyResult(new Property("Size", holder, new MemberModifiers()), holder, []);

        var throughField = Assert.IsType<FieldResult>(ConstructionScope.Through(field, construction));
        var throughProperty = Assert.IsType<PropertyResult>(ConstructionScope.Through(property, construction));

        Assert.Same(field.Field, throughField.Field);
        Assert.Equal<ConstructedType>([construction, inherited], throughField.BaseConstructions);
        Assert.Same(property.Property, throughProperty.Property);
        Assert.Equal<ConstructedType>([construction], throughProperty.BaseConstructions);
    }

    [Fact]
    public void ThroughPrependsTheConstructionToEveryMethodsPath()
    {
        var (construction, inherited) = Constructions();
        var holder = HandBuiltModel.Class("Holder");
        var own = DeclarationFragments.Method(holder, "Get", holder);
        var reached = DeclarationFragments.Method(holder, "Get", holder, holder);
        var group = new MethodGroupResult([own, reached], new Dictionary<Method, IReadOnlyList<ConstructedType>> { [reached] = [inherited] });

        var through = Assert.IsType<MethodGroupResult>(ConstructionScope.Through(group, construction));

        Assert.Equal<Method>([own, reached], through.Methods);
        Assert.NotNull(through.Paths);
        Assert.Equal<ConstructedType>([construction], through.Paths[own]);
        Assert.Equal<ConstructedType>([construction, inherited], through.Paths[reached]);
    }

    private static (ConstructedType Construction, ConstructedType Inherited) Constructions()
    {
        var argument = HandBuiltModel.Class("Int32");
        return (new ConstructedType(Generic("Box<>", null, "T"), [argument]), new ConstructedType(Generic("Base<>", null, "B"), [argument]));
    }

    private static LookupRequest Static(string name)
    {
        return new LookupRequest(name, MemberVisibility.StaticOnly, null);
    }

    // class Outer<T> { static T count; static T Size { get; } static T Next(); class Own { } }
    private static (ClassType Outer, ClassType Source) Enclosed(bool isGeneric = true)
    {
        var outer = isGeneric ? Generic("Outer<>", null, "T") : Generic("Outer", null);
        var modifiers = new MemberModifiers { IsStatic = true };
        outer.FieldsList.Add(new Field("count", outer, OwnershipKind.Unrestricted, modifiers));
        outer.PropertiesList.Add(new Property("Size", outer, modifiers));
        outer.MethodsList.Add(new Method("Next", outer, [], modifiers) { DeclaringType = outer });
        return (outer, new ClassType("Own", "Probe", outer.Scope, outer, null));
    }

    private static ClassType Generic(string name, ClassType? declaring, params string[] parameters)
    {
        var type = new ClassType(name, "Probe", declaring?.Scope ?? new Scope(null), declaring, null);
        foreach(var parameter in parameters)
        {
            type.TypeParametersList.Add(new TypeParameter(parameter, type.TypeParametersList.Count, type.Scope, type));
        }

        return type;
    }

    private static MemberScope Declaring(params (string Name, IMistType Type)[] types)
    {
        var scope = new MemberScope(null);
        foreach(var (name, type) in types)
        {
            scope.DeclareType(name, type);
        }

        return scope;
    }

    private static IMistType Find(Scope scope, string name)
    {
        return Answer(scope, name).Type;
    }

    private static TypeResult Answer(Scope scope, string name, MemberVisibility visibility = MemberVisibility.None)
    {
        return Assert.IsType<TypeResult>(scope.Lookup(new LookupRequest(name, visibility, null)));
    }

    private sealed class Answering(LookupResult answer) : Scope(null)
    {
        protected override LookupResult LookupSelf(LookupRequest request)
        {
            return answer;
        }
    }
}