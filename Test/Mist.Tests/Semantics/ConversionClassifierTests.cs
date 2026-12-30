using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ConversionClassifierTests
{
    [Theory]
    [InlineData("dog", "dog", "Identity")]
    [InlineData("dog", "animal", "Implicit")]
    [InlineData("animal", "dog", "None")]
    [InlineData("i", "l", "Implicit")]
    [InlineData("l", "i", "None")]
    [InlineData("d", "i", "None")]
    [InlineData("i", "mixed", "Implicit")]
    [InlineData("mixed", "i", "None")]
    [InlineData("i", "u", "Implicit")]
    [InlineData("u", "i", "None")]
    [InlineData("box", "intBox", "Implicit")]
    [InlineData("box", "textBox", "None")]
    [InlineData("color", "b", "Implicit")]
    [InlineData("color", "i", "Implicit")]
    [InlineData("i", "color", "None")]
    [InlineData("b", "color", "Explicit")]
    [InlineData("d", "color", "None")]
    [InlineData("i", "priority", "Explicit")]
    [InlineData("b", "priority", "Explicit")]
    [InlineData("l", "priority", "None")]
    [InlineData("color", "priority", "Explicit")]
    [InlineData("priority", "wide", "Explicit")]
    [InlineData("wide", "priority", "None")]
    [InlineData("meters", "d", "Explicit")]
    [InlineData("d", "meters", "Explicit")]
    [InlineData("feet", "meters", "None")]
    [InlineData("adult", "i", "Implicit")]
    [InlineData("i", "adult", "Explicit")]
    [InlineData("celsius", "kelvin", "Explicit")]
    [InlineData("kelvin", "celsius", "None")]
    [InlineData("i", "level", "Implicit")]
    [InlineData("priority", "level", "Implicit")]
    [InlineData("color", "level", "Implicit")]
    [InlineData("l", "level", "None")]
    [InlineData("lit", "arr", "Implicit")]
    [InlineData("two", "arr", "Implicit")]
    [InlineData("arr", "lit", "Implicit")]
    [InlineData("lit", "two", "Identity")]
    [InlineData("two", "three", "None")]
    public void TheClassificationBetweenTwoTypesIsTheStatedOne(string from, string to, string expected)
    {
        var types = Types();

        Assert.Equal(Enum.Parse<ConversionKind>(expected), ConversionClassifier.Classify(types[from], types[to]));
    }

    [Fact]
    public void ATypeParameterIsWithinItsConstraintAndNothingBelowIt()
    {
        var animal = HandBuiltModel.Class("Animal");
        var dog = HandBuiltModel.Class("Dog", animal);
        var parameter = HandBuiltModel.Class("Holder<>").AddTypeParameter("T");
        parameter.ConstraintsList.Add(new TypeConstraint(animal));

        Assert.Equal(ConversionKind.Identity, ConversionClassifier.Classify(parameter, parameter));
        Assert.Equal(ConversionKind.Implicit, ConversionClassifier.Classify(parameter, animal));
        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(animal, parameter));
        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(parameter, dog));
    }

    [Fact]
    public void AValueParameterIsWithinItsDomain()
    {
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        var owner = HandBuiltModel.Class("Sized<>");
        var count = new TypeParameter("Count", 0, owner.Scope, owner)
        {
            IsDependent = true,
            Domain = HandBuiltModel.Refined(integer, "PositiveInt"),
        };
        owner.TypeParametersList.Add(count);

        Assert.Equal(ConversionKind.Implicit, ConversionClassifier.Classify(count, integer));
        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(integer, count));
    }

    [Fact]
    public void AConstructedAliasIsWhatItNamesOnceAnInternerCanExpandIt()
    {
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        var boolean = model.Type("Boolean");
        var alias = new TypeAlias("Pred<>", "Probe", new Scope(null), null,
            ParsedSyntax.Parse("type Pred<T> = func<T, bool>;", MistParser.WithPositions.ParseTypeAliasDeclaration));
        var t = alias.AddTypeParameter("T");
        alias.AliasedType = model.Interner.GetOrCreateFunctionType([t], boolean);
        var unexpanded = model.Interner.GetOrCreateConstructedType(alias, [integer]);
        var function = model.Interner.GetOrCreateFunctionType([integer], boolean);

        Assert.Equal(ConversionKind.Identity, ConversionClassifier.Classify(function, unexpanded, model.Interner));
        Assert.Equal(ConversionKind.Identity, ConversionClassifier.Classify(unexpanded, function, model.Interner));
        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(function, unexpanded));
    }

    [Fact]
    public void AFunctionTypeAndADelegateOfTheSameShapeReachEachOther()
    {
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        var boolean = model.Type("Boolean");
        var delegateBase = new ClassType("MulticastDelegate", "System", new Scope(null), null, null);
        var predicate = HandBuiltModel.Class("Predicate<>", delegateBase);
        var argument = predicate.AddTypeParameter("T");
        _ = BindingFragments.Member(predicate, "Invoke", boolean, argument);
        var comparison = HandBuiltModel.Class("Comparison<>", delegateBase);
        var compared = comparison.AddTypeParameter("T");
        _ = BindingFragments.Member(comparison, "Invoke", integer, compared, compared);
        var even = model.Interner.GetOrCreateFunctionType([integer], boolean);
        var named = model.Interner.GetOrCreateConstructedType(predicate, [integer]);
        var other = model.Interner.GetOrCreateConstructedType(comparison, [integer]);

        Assert.Equal(ConversionKind.Implicit, ConversionClassifier.Classify(even, named));
        Assert.Equal(ConversionKind.Implicit, ConversionClassifier.Classify(named, even));
        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(even, other));
    }

    [Fact]
    public void ASentinelIsUnclassifiedRatherThanRefused()
    {
        var integer = new HandBuiltModel().Type("Int32");

        Assert.Equal(ConversionKind.Unclassified, ConversionClassifier.Classify(ErrorType.Instance, integer));
        Assert.Equal(ConversionKind.Unclassified, ConversionClassifier.Classify(integer, ErrorType.Instance));
    }

    private static Dictionary<string, IMistType> Types()
    {
        var model = new HandBuiltModel();
        var interner = model.Interner;
        var integer = model.Type("Int32");
        var wide = model.Type("Int64");
        var number = model.Type("Double");
        var octet = model.Type("Byte");
        var text = model.Type("String");
        var animal = HandBuiltModel.Class("Animal");
        var dog = HandBuiltModel.Class("Dog", animal);
        var abstraction = new AbstractType("IBox<>", "Probe", new Scope(null), null, null);
        _ = abstraction.AddTypeParameter("T");
        var box = HandBuiltModel.Class("Box<>");
        var boxed = box.AddTypeParameter("T");
        box.BaseAbstractTypes.Add(interner.GetOrCreateConstructedType(abstraction, [boxed]));
        var celsius = HandBuiltModel.Class("Celsius");
        var kelvin = HandBuiltModel.Class("Kelvin");
        _ = HandBuiltModel.Conversion(celsius, celsius, kelvin, isImplicit: false);
        var level = HandBuiltModel.Class("Level");
        _ = HandBuiltModel.Conversion(level, integer, level);
        var array = model.Type("Array<,>");
        _ = array.AddTypeParameter("TValue");
        array.TypeParametersList.Add(new TypeParameter("Length", 1, array.Scope, array) { IsDependent = true, Domain = integer });
        var two = interner.GetOrCreateConstructedType(array, [integer, interner.LiftLiteral(integer, 2)]);
        return new Dictionary<string, IMistType>(StringComparer.Ordinal)
        {
            ["dog"] = dog,
            ["animal"] = animal,
            ["i"] = integer,
            ["l"] = wide,
            ["d"] = number,
            ["b"] = octet,
            ["mixed"] = interner.GetOrCreateUnionType([integer, text]),
            ["u"] = UnknownType.Instance,
            ["box"] = interner.GetOrCreateConstructedType(box, [integer]),
            ["intBox"] = interner.GetOrCreateConstructedType(abstraction, [integer]),
            ["textBox"] = interner.GetOrCreateConstructedType(abstraction, [text]),
            ["color"] = HandBuiltModel.Enum("Color", octet),
            ["priority"] = HandBuiltModel.Enum("Priority", integer),
            ["wide"] = HandBuiltModel.Enum("Wide", wide),
            ["meters"] = Newtype("Meters", number),
            ["feet"] = Newtype("Feet", number),
            ["adult"] = HandBuiltModel.Refined(integer, "AdultAge"),
            ["celsius"] = celsius,
            ["kelvin"] = kelvin,
            ["level"] = level,
            ["arr"] = interner.GetOrCreateConstructedType(array, [integer, interner.GetOrCreateUnknownValue(integer)]),
            ["lit"] = two,
            ["two"] = two,
            ["three"] = interner.GetOrCreateConstructedType(array, [integer, interner.LiftLiteral(integer, 3)]),
        };
    }

    private static Newtype Newtype(string name, IMistType source)
    {
        var syntax = ParsedSyntax.Parse($"type {name} = new double;", MistParser.WithPositions.ParseNewtypeDeclaration);
        return new Newtype(name, "Probe", new Scope(null), null, syntax) { SourceType = source };
    }
}