using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class AttributeFlagsBindingTests
{
    private static readonly ClassType AttributeBase = new("Attribute", "System", null, null, null);
    private readonly FlagsFragments f = new();
    private readonly ClassType marker = HandBuiltModel.Class("MarkerAttribute", AttributeBase);

    public AttributeFlagsBindingTests()
    {
        f.Fragments.Register(marker);
        f.Fragments.Register(f.Built.Type("Char"));
        f.Access.MembersList.AddRange([new EnumMember("Read", false, null), new EnumMember("Write", false, null)]);
        f.Share.MembersList.Add(new EnumMember("Open", false, null));
        foreach(var number in new[] { "Int32", "Double" })
        {
            Assert.IsAssignableFrom<ConcreteType>(f.Built.Type(number)).BaseType = Assert.IsAssignableFrom<ConcreteType>(f.Built.Type("Object"));
        }
    }

    [Theory]
    [InlineData("empty", 0)]
    [InlineData("two", 2)]
    [InlineData("nested", 2)]
    [InlineData("parenthesized", 1)]
    public void ALiteralWhereEveryConstructorTakesTheEnumIsOneValueOfIt(string form, int count)
    {
        Declare(f.Access);
        Declare(f.Text);
        Declare(f.Access, f.Integer);

        var text = form switch
        {
            "empty" => "[Marker([])]",
            "two" => "[Marker([Access.Read, Access.Write])]",
            "nested" => "[Marker([[Access.Read, Access.Write], Access.Write])]",
            _ => "[Marker(([Access.Read]))]",
        };
        var bound = Assert.Single(Apply(text).PositionalArguments);

        AssertFlags(bound, f.Access, count);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void OnlyTheConstructorsTheOtherArgumentsFitAreAsked()
    {
        Declare(f.Access, f.Text);
        Declare(f.Array(f.Access), f.Integer);

        var applied = Apply("""[Marker([Access.Read, Access.Write], "x")]""");

        AssertFlags(applied.PositionalArguments[0], f.Access, 2);
        Assert.Same(f.Text, applied.PositionalArguments[1].Type);
        Assert.Empty(f.Errors);
    }

    [Theory]
    [InlineData("array")]
    [InlineData("unknown")]
    [InlineData("params")]
    public void ALiteralAConstructorTakesAsAnArrayStaysOne(string taken)
    {
        Declare(f.Access);
        Declare(taken == "unknown" ? UnknownType.Instance : f.Array(f.Access));
        marker.ConstructorsList[^1].ParametersList[0].IsFlattened = taken == "params";

        var literal = Assert.IsType<ArrayLiteralExpression>(Assert.Single(Apply("[Marker([Access.Read, Access.Write])]").PositionalArguments));

        Assert.Same(f.Access, literal.ElementType);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void SeveralLiteralsForAParamsParameterAreEachOneElement()
    {
        Declare(f.Array(f.Access));
        marker.ConstructorsList[0].ParametersList[0].IsFlattened = true;

        var applied = Apply("[Marker([Access.Read, Access.Write], [Access.Read])]");

        AssertFlags(applied.PositionalArguments[0], f.Access, 2);
        AssertFlags(applied.PositionalArguments[1], f.Access, 1);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void ConstructorsOfTwoFlagsEnumsAreToldApartByTheElements()
    {
        Declare(f.Access);
        Declare(f.Share);

        AssertFlags(Assert.Single(Apply("[Marker([Share.Open])]").PositionalArguments), f.Share, 1);
        Assert.Empty(f.Errors);
    }

    [Theory]
    [InlineData("two enums")]
    [InlineData("an array")]
    [InlineData("no constructor")]
    public void AnEmptyLiteralTheConstructorsDisagreeOnKeepsItsError(string declared)
    {
        if(declared != "no constructor")
        {
            Declare(f.Access);
            Declare(declared == "two enums" ? f.Share : f.Array(f.Text));
        }

        _ = Assert.IsType<ErrorExpression>(Assert.Single(Apply("[Marker([])]").PositionalArguments));
        Assert.Equal(["MIST0375"], f.Errors);
    }

    [Fact]
    public void AConstructorTheAttributeCannotReachIsNotAsked()
    {
        Declare(f.Access);
        Declare(f.Array(f.Access));
        var hidden = marker.ConstructorsList[^1];
        marker.ConstructorsList[^1] = new Constructor(hidden.Name, marker, hidden.ParametersList, new MemberModifiers { Accessibility = Accessibility.Private })
        {
            DeclaringType = marker,
        };

        AssertFlags(Assert.Single(Apply("[Marker([Access.Read])]").PositionalArguments), f.Access, 1);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void AGenericAttributeIsAskedWithItsTypeArgument()
    {
        var parameter = new TypeParameter("T", 0, marker.Scope, marker);
        var generic = HandBuiltModel.Class("TypedAttribute<>", AttributeBase);
        generic.TypeParametersList.Add(parameter);
        generic.ConstructorsList.Add(Constructor(generic, parameter));
        f.Fragments.Register(generic);

        var applied = Apply("[Typed<Access>([Access.Read])]");

        AssertFlags(Assert.Single(applied.PositionalArguments), f.Access, 1);
        Assert.Empty(f.Errors);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ANamedArgumentIsReadByTheTypeOfItsPropertyOrField(bool isField, bool isInherited)
    {
        var declaring = isInherited ? HandBuiltModel.Class("BaseAttribute", AttributeBase) : marker;
        marker.BaseType = isInherited ? declaring : marker.BaseType;
        Store(declaring, "Rights", f.Access, isField);
        Store(declaring, "Many", f.Array(f.Access), isField);

        var applied = Apply("[Marker(Rights = [Access.Read, Access.Write], Many = [Access.Read, Access.Write])]");

        AssertFlags(applied.NamedArguments[0].Value, f.Access, 2);
        _ = Assert.IsType<ArrayLiteralExpression>(applied.NamedArguments[1].Value);
        Assert.Empty(f.Errors);
    }

    [Theory]
    [InlineData("number", false)]
    [InlineData("number", true)]
    [InlineData("variable", false)]
    [InlineData("cast", false)]
    [InlineData("another enum", false)]
    [InlineData("nested", false)]
    [InlineData("nested", true)]
    public void AnInvalidFlagsLiteralIsRetainedForTheMigrationRule(string form, bool isNamed)
    {
        Declare();
        Declare(f.Access);
        Store(marker, "Rights", f.Access, isField: false);
        Store(marker, "Held", f.Access, isField: true, isStatic: true);
        var element = form switch
        {
            "number" => "1",
            "variable" => "MarkerAttribute.Held",
            "cast" => "(Access)1",
            "another enum" => "Share.Open",
            _ => "[Access.Read, 1]",
        };
        var text = isNamed ? $"[Marker(Rights = [Access.Write, {element}])]" : $"[Marker([Access.Write, {element}])]";
        var applied = Apply(text);
        _ = Assert.IsType<FlagsLiteralExpression>(isNamed ? applied.NamedArguments[0].Value : applied.PositionalArguments[0]);

        Assert.Empty(f.Errors);
    }

    [Theory]
    [InlineData("number")]
    [InlineData("only numbers")]
    [InlineData("another enum")]
    [InlineData("nested")]
    public void AnInvalidFlagsLiteralIsRetainedBesideOtherConstructorSignatures(string form)
    {
        Declare(f.Access);
        Declare(f.Integer);
        Declare(f.Text);

        var text = form switch
        {
            "number" => "[Marker([Access.Read, 1])]",
            "only numbers" => "[Marker([1])]",
            "another enum" => "[Marker([Share.Open])]",
            _ => "[Marker([Access.Read, [Access.Write, 1]])]",
        };
        var bound = Assert.Single(Apply(text).PositionalArguments);

        Assert.Same(f.Access, bound.Type);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void AZeroFitsTheEnumBesideALiteralTakenAsAnArray()
    {
        Declare(f.Access, f.Integer);
        Declare(f.Array(f.Access), f.Share);

        var applied = Apply("[Marker([Access.Read, Access.Write], 0)]");

        _ = Assert.IsType<ArrayLiteralExpression>(applied.PositionalArguments[0]);
        Assert.Empty(f.Errors);
    }

    [Theory]
    [InlineData("sum", "Byte")]
    [InlineData("zero sum", "Share")]
    [InlineData("field", "Int16")]
    [InlineData("real zero", "Share")]
    [InlineData("enum member", "Share")]
    [InlineData("enum member", "Object")]
    [InlineData("sum", "refined")]
    public void AConstantThatReachesTheArraysConstructorKeepsTheArray(string constant, string beside)
    {
        Declare(f.Access, f.Built.Type("Object"));
        Declare(f.Array(f.Access), Slot(beside));

        var applied = Apply($"[Marker([Access.Read, Access.Write], {Constant(constant)})]");

        Assert.Empty(f.Errors);
        _ = Assert.IsType<ArrayLiteralExpression>(applied.PositionalArguments[0]);
    }

    [Theory]
    [InlineData("cast", "Object", "Byte")]
    [InlineData("cast", "Object", "Share")]
    [InlineData("quotient", "Object", "Byte")]
    [InlineData("sum", "Byte", "String")]
    [InlineData("zero sum", "Share", "String")]
    [InlineData("quotient", "Int32", "String")]
    [InlineData("field", "Int16", "String")]
    [InlineData("field", "Int32", "Byte")]
    [InlineData("sum", "Int32", "Share")]
    [InlineData("real", "Double", "Share")]
    [InlineData("character", "Char", "Share")]
    [InlineData("enum member", "Share", "Int32")]
    [InlineData("enum member", "Share", "Int64")]
    [InlineData("enum member", "Object", "Int32")]
    [InlineData("enum member", "Share", "Access")]
    public void AConstantOnlyTheEnumsConstructorTakesLeavesTheLiteralAsFlags(string constant, string beside, string besideArray)
    {
        Declare(f.Access, Slot(beside));
        Declare(f.Array(f.Access), Slot(besideArray));

        var applied = Apply($"[Marker([Access.Read, Access.Write], {Constant(constant)})]");

        Assert.Empty(f.Errors);
        AssertFlags(applied.PositionalArguments[0], f.Access, 2);
    }

    [Theory]
    [InlineData("an array")]
    [InlineData("two enums")]
    public void ALiteralNoConstructorTakesStaysAnArrayWhereTheyDisagree(string declared)
    {
        Declare(f.Access);
        Declare(declared == "an array" ? f.Array(f.Text) : f.Share);
        Declare(f.Integer);

        var literal = Assert.IsType<ArrayLiteralExpression>(Assert.Single(Apply("[Marker([1])]").PositionalArguments));

        Assert.Same(f.Integer, literal.ElementType);
        Assert.Equal(["MIST0390"], f.Errors);
    }

    [Fact]
    public void TheAttributeRecordsTheNarrowestProvenTarget()
    {
        var small = f.Built.Type("Byte");
        Declare(f.Built.Type("Int64"));
        Declare(small);

        var attribute = Apply("[Marker(1)]");

        Assert.Same(small, Assert.Single(attribute.Form!.Value.Arguments).Target);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void SignedAndUnsignedAttributeConstructorsTie()
    {
        Declare(f.Built.Type("Byte"));
        Declare(f.Built.Type("SByte"));

        var attribute = Apply("[Marker(1)]");

        Assert.Null(attribute.Form);
        Assert.Equal(["MIST0386"], f.Errors);
    }

    [Fact]
    public void AnElementThatDoesNotResolveIsReportedOnce()
    {
        Declare(f.Access);

        _ = Apply("[Marker([Access.Read, Access.Missing])]");

        Assert.Equal(["MIST0301"], f.Errors);
    }

    private string Constant(string form)
    {
        if(form == "quotient")
        {
            DeclareDivision();
        }
        else if(form == "field")
        {
            DeclareTimeout();
        }

        return form switch
        {
            "sum" => "2 + 3",
            "zero sum" => "1 - 1",
            "quotient" => "6 / 3",
            "field" => "Timeout.Infinite",
            "cast" => "(Int32)Access.Read",
            "real zero" => "0.0",
            "enum member" => "Share.Open",
            "real" => "1.5",
            _ => "'a'",
        };
    }

    private void DeclareDivision()
    {
        var integer = f.Built.Type("Int32");
        var result = new ResultModel().Result(integer, f.Built.Type("DivisionError"));
        integer.OperatorsList.Add(new Operator(OperatorKind.Slash, result, [new Parameter("a", integer), new Parameter("b", integer)],
            DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = integer,
        });
    }

    private void DeclareTimeout()
    {
        var timeout = HandBuiltModel.Class("Timeout");
        timeout.FieldsList.Add(new Field("Infinite", f.Integer, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsStatic = true, IsClrProjected = true })
        {
            DeclaringType = timeout,
            Initializer = HandBuiltModel.Literal(f.Integer, -1),
        });
        f.Fragments.Register(timeout);
    }

    private IMistType Slot(string name)
    {
        return name switch
        {
            "Share" => f.Share,
            "Access" => f.Access,
            "refined" => HandBuiltModel.Refined(f.Integer),
            _ => f.Built.Type(name),
        };
    }

    private static void AssertFlags(Expression bound, EnumType type, int count)
    {
        var literal = Assert.IsType<FlagsLiteralExpression>(bound);
        Assert.Same(type, literal.Type);
        Assert.Equal(count, literal.Elements.Count);
    }

    private void Declare(params IMistType[] parameters)
    {
        marker.ConstructorsList.Add(Constructor(marker, parameters));
    }

    private static Constructor Constructor(ClassType owner, params IMistType[] parameters)
    {
        return new Constructor(
            MistType.StripArity(owner.Name), owner, [.. parameters.Select((type, i) => new Parameter($"p{i}", type))], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = owner,
        };
    }

    private static void Store(ClassType owner, string name, IMistType type, bool isField, bool isStatic = false)
    {
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = isStatic };
        if(isField)
        {
            owner.FieldsList.Add(new Field(name, type, OwnershipKind.Unrestricted, modifiers) { DeclaringType = owner });
        }
        else
        {
            owner.PropertiesList.Add(new Property(name, type, modifiers) { DeclaringType = owner, Getter = new PropertyAccessor(), Setter = new PropertyAccessor() });
        }
    }

    private DeclaredAttribute Apply(string text)
    {
        var attribute = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseAttributeList);
        var applied = new List<DeclaredAttribute>();
        f.Fragments.Builder.Attributes.Build([attribute], applied, f.Fragments.Types);

        return Assert.Single(applied);
    }
}