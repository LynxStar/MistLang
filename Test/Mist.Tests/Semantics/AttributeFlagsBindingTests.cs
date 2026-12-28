using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.BindingFragments;
using static Mist.Tests.Helpers.FlagsFragments;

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

        var bound = Assert.Single(Apply(form switch
        {
            "empty" => Literal(),
            "two" => Literal(Read, Write),
            "nested" => Literal(Literal(Read, Write), Write),
            _ => Parenthesized(Literal(Read)),
        }).PositionalArguments);

        AssertFlags(bound, f.Access, count);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void OnlyTheConstructorsTheOtherArgumentsFitAreAsked()
    {
        Declare(f.Access, f.Text);
        Declare(f.Array(f.Access), f.Integer);

        var applied = Apply(Literal(Read, Write), Expression(StringLiteral("x")));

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

        var literal = Assert.IsType<ArrayLiteralExpression>(Assert.Single(Apply(Literal(Read, Write)).PositionalArguments));

        Assert.Same(f.Access, literal.ElementType);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void SeveralLiteralsForAParamsParameterAreEachOneElement()
    {
        Declare(f.Array(f.Access));
        marker.ConstructorsList[0].ParametersList[0].IsFlattened = true;

        var applied = Apply(Literal(Read, Write), Literal(Read));

        AssertFlags(applied.PositionalArguments[0], f.Access, 2);
        AssertFlags(applied.PositionalArguments[1], f.Access, 1);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void ConstructorsOfTwoFlagsEnumsAreToldApartByTheElements()
    {
        Declare(f.Access);
        Declare(f.Share);

        AssertFlags(Assert.Single(Apply(Literal(Member("Share", "Open"))).PositionalArguments), f.Share, 1);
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

        _ = Assert.IsType<ErrorExpression>(Assert.Single(Apply(Literal()).PositionalArguments));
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

        AssertFlags(Assert.Single(Apply(Literal(Read)).PositionalArguments), f.Access, 1);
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

        var applied = Apply(new AttributeNode { Name = Name("Typed"), TypeArgs = TypeArguments("Access") }, [Positional(Literal(Read))]);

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

        var applied = Apply(Marker, [Named("Rights", Literal(Read, Write)), Named("Many", Literal(Read, Write))]);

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
        var number = Expression(IntegerLiteral("1"));
        var element = form switch
        {
            "number" => number,
            "variable" => Member("MarkerAttribute", "Held"),
            "cast" => Cast("Access", number),
            "another enum" => Member("Share", "Open"),
            _ => Literal(Read, number),
        };

        var applied = Apply(Marker, [isNamed ? Named("Rights", Literal(Write, element)) : Positional(Literal(Write, element))]);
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
        var number = Expression(IntegerLiteral("1"));

        var bound = Assert.Single(Apply(form switch
        {
            "number" => Literal(Read, number),
            "only numbers" => Literal(number),
            "another enum" => Literal(Member("Share", "Open")),
            _ => Literal(Read, Literal(Write, number)),
        }).PositionalArguments);

        Assert.Same(f.Access, bound.Type);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void AZeroFitsTheEnumBesideALiteralTakenAsAnArray()
    {
        Declare(f.Access, f.Integer);
        Declare(f.Array(f.Access), f.Share);

        var applied = Apply(Literal(Read, Write), Expression(IntegerLiteral("0")));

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

        var applied = Apply(Literal(Read, Write), Constant(constant));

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

        var applied = Apply(Literal(Read, Write), Constant(constant));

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

        var literal = Assert.IsType<ArrayLiteralExpression>(Assert.Single(Apply(Literal(Expression(IntegerLiteral("1")))).PositionalArguments));

        Assert.Same(f.Integer, literal.ElementType);
        Assert.Equal(["MIST0390"], f.Errors);
    }

    [Fact]
    public void TheAttributeRecordsTheNarrowestProvenTarget()
    {
        var small = f.Built.Type("Byte");
        Declare(f.Built.Type("Int64"));
        Declare(small);

        var attribute = Apply(Expression(IntegerLiteral("1")));

        Assert.Same(small, Assert.Single(attribute.Form!.Value.Arguments).Target);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void SignedAndUnsignedAttributeConstructorsTie()
    {
        Declare(f.Built.Type("Byte"));
        Declare(f.Built.Type("SByte"));

        var attribute = Apply(Expression(IntegerLiteral("1")));

        Assert.Null(attribute.Form);
        Assert.Equal(["MIST0386"], f.Errors);
    }

    [Fact]
    public void AnElementThatDoesNotResolveIsReportedOnce()
    {
        Declare(f.Access);

        _ = Apply(Literal(Read, Member("Access", "Missing")));

        Assert.Equal(["MIST0301"], f.Errors);
    }

    private static ExpressionNode Read => Member("Access", "Read");

    private static ExpressionNode Write => Member("Access", "Write");

    private static AttributeNode Marker => new() { Name = Name("Marker") };

    private static ExpressionNode Member(string type, string name)
    {
        var member = At<MemberAccessSuffixPostfixSuffixNode>();
        member.Name = Token(name);
        return Expression(Identifier(type), member);
    }

    private ExpressionNode Constant(string form)
    {
        return form switch
        {
            "sum" => MistAstGenerator.MakeAdditive(Number("2"), Number("3")),
            "zero sum" => MistAstGenerator.MakeAdditive(Number("1"), Number("1"), "-"),
            "quotient" => Quotient(),
            "field" => Infinite(),
            "cast" => Cast("Int32", Read),
            "real zero" => Expression(FloatLiteral("0.0")),
            "enum member" => Member("Share", "Open"),
            "real" => Expression(FloatLiteral("1.5")),
            _ => Expression(CharacterLiteral('a')),
        };
    }

    private ExpressionNode Quotient()
    {
        var integer = f.Built.Type("Int32");
        var result = new ResultModel().Result(integer, f.Built.Type("DivisionError"));
        integer.OperatorsList.Add(new Operator(OperatorKind.Slash, result, [new Parameter("a", integer), new Parameter("b", integer)],
            DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = integer,
        });

        return MistAstGenerator.MakeMultiplicative(Number("6"), Number("3"), "/");
    }

    private ExpressionNode Infinite()
    {
        var timeout = HandBuiltModel.Class("Timeout");
        timeout.FieldsList.Add(new Field("Infinite", f.Integer, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsStatic = true, IsClrProjected = true })
        {
            DeclaringType = timeout,
            Initializer = HandBuiltModel.Literal(f.Integer, -1),
        });
        f.Fragments.Register(timeout);

        return Member("Timeout", "Infinite");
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

    private static ExpressionNode Number(string digits)
    {
        return Expression(IntegerLiteral(digits));
    }

    private static PrimaryNode FloatLiteral(string text)
    {
        var literal = At<FloatLiteralExpressionPrimaryNode>();
        literal.FloatLiteral = Token(text);
        return literal;
    }

    private static PrimaryNode CharacterLiteral(char character)
    {
        var literal = At<CharLiteralExpressionPrimaryNode>();
        literal.CharLiteral = Token($"'{character}'");
        return literal;
    }

    private static PrimaryNode StringLiteral(string text)
    {
        var literal = At<StringLiteralExpressionPrimaryNode>();
        literal.StringLiteral = Token($"\"{text}\"");
        return literal;
    }

    private static PrimaryNode IntegerLiteral(string digits)
    {
        var literal = At<IntegerLiteralExpressionPrimaryNode>();
        literal.IntegerLiteral = Token(digits);
        return literal;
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

    private static PositionalAttributeArgumentAttributeArgumentNode Positional(ExpressionNode value)
    {
        return new() { Value = new RegularExpressionAttributeExpressionNode { Expr = value } };
    }

    private static NamedAttributeArgumentAttributeArgumentNode Named(string name, ExpressionNode value)
    {
        return new() { Name = Token(name), Value = new RegularExpressionAttributeExpressionNode { Expr = value } };
    }

    private DeclaredAttribute Apply(params ExpressionNode[] arguments)
    {
        return Apply(Marker, [.. arguments.Select(Positional)]);
    }

    private DeclaredAttribute Apply(AttributeNode attribute, IReadOnlyList<AttributeArgumentNode> arguments)
    {
        attribute.Arguments = new AttributeArgumentsNode
        {
            ArgList = new AttributeArgumentListNode { AttributeArgument = arguments[0], AttributeArguments = [.. arguments.Skip(1)] },
        };
        var applied = new List<DeclaredAttribute>();
        f.Fragments.Builder.Attributes.Build([new AttributeListNode { Attribute = attribute }], applied, f.Fragments.Types);

        return Assert.Single(applied);
    }
}