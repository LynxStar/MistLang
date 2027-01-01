using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class EnumUnderlyingInferenceTests
{
    [Theory]
    [InlineData("enum E { A = 200, B = 1000 }", "int")]
    [InlineData("enum E { A = -10, B = 40 }", "int")]
    [InlineData("enum E { A = \"N\", B = \"S\" }", "string")]
    [InlineData("enum E { A = 0.5, B = 1.0 }", "double")]
    [InlineData("enum E { A = true, B = false }", "bool")]
    [InlineData("enum E { A = Other.One }", "Other")]
    public void AnEnumWhoseValuesShareOneType_TakesThatType(string declaration, string expected)
    {
        Assert.Equal(expected, UnderlyingOf(declaration));
    }

    [Theory]
    [InlineData("enum E { A = 1, B = \"x\" }", "int | string")]
    [InlineData("enum E { A = \"x\", B = 1, C = 2 }", "int | string")]
    [InlineData("enum E { A = 1, B = 3000000000L }", "int | long")]
    public void AnEnumWhoseValuesDifferInType_TakesTheUnionOfThem(string declaration, string expected)
    {
        Assert.Equal(expected, UnderlyingOf(declaration));
    }

    [Theory]
    [InlineData("enum E { A, B }", "byte")]
    [InlineData("enum E : long { A = 1, B = 2 }", "long")]
    [InlineData("enum E : int | string { A = 1 }", "int | string")]
    public void AnEnumWithNoWrittenValueOrWithAnAnnotation_TakesNothingFromItsValues(string declaration, string expected)
    {
        var f = new BindingFragments();
        var type = Declare(f, $"public {declaration}");
        Assert.Equal(expected, TypeDisplay.Mist(type.UnderlyingType!));
        EnumMemberBinder.BindAll(type, f.Builder);
        Assert.Empty(f.Diagnostics.Admitted);
        Assert.Equal(expected, TypeDisplay.Mist(type.UnderlyingType!));
    }

    [Theory]
    [InlineData("enum E { A = 1, B = E.A }", "int")]
    [InlineData("enum E { B = E.A, A = 1 }", "int")]
    [InlineData("enum E { A = \"N\", B = E.A }", "string")]
    [InlineData("enum E { A, B = E.A }", "byte")]
    public void AMemberWrittenAsAnother_TakesTheBaseTheOthersDecide(string declaration, string expected)
    {
        Assert.Equal(expected, UnderlyingOf(declaration));
    }

    [Theory]
    [InlineData("enum E { A = 200, B }", "int", 1, 201)]
    [InlineData("enum E { A, B = 20 }", "int", 0, 0)]
    [InlineData("enum E { A = \"N\", B }", "string", 1, "B")]
    public void AnOmittedValue_IsInferredOverTheBaseTheWrittenValuesDecide(
        string declaration, string expected, int omitted, object value)
    {
        var enumType = Bind(declaration);

        Assert.Equal(expected, TypeDisplay.Mist(enumType.UnderlyingType!));
        Assert.Equal(value, Assert.IsType<LiteralExpression>(enumType.MembersList[omitted].Value).Value);
    }

    [Fact]
    public void AnInferredBase_IsAlreadyKnownWhenABodyChoosesAnOperatorThroughIt()
    {
        var f = new BindingFragments();
        var code = Declare(f, "public enum Code { Ok = 200 }");
        Assert.Null(code.UnderlyingType);
        var fathoms = HandBuiltModel.Class("Fathoms");
        var fromDouble = HandBuiltModel.Conversion(fathoms, f.Built.Type("Double"), fathoms, isImplicit: false);
        _ = HandBuiltModel.Conversion(fathoms, f.Built.Type("String"), fathoms, isImplicit: false);
        f.Register(fathoms);
        var owner = new ClassType("Probe", "Probe", f.Types, null, null);
        var body = new Block(ParsedSyntax.Parse("{ var f = (Fathoms)Code.Ok; }", MistParser.WithPositions.ParseBlock));
        owner.MethodsList.Add(new Method("Run", f.Built.Type("Void"), [], DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope) { IsStatic = true },
            Body = body,
        });

        MemberBinder.BindInOrder([owner, code], [], f.Builder);

        Assert.Empty(f.Diagnostics.Admitted);
        Assert.Same(f.Built.Type("Int32"), code.UnderlyingType);
        var local = Assert.IsType<LocalDeclarationStatement>(Assert.Single(body.Statements));
        Assert.Same(fromDouble, Assert.IsType<CastExpression>(local.Initializer).Operator);
    }

    private static string UnderlyingOf(string declaration)
    {
        return TypeDisplay.Mist(Bind(declaration).UnderlyingType!);
    }

    private static EnumType Bind(string declaration)
    {
        var f = new BindingFragments();
        var other = HandBuiltModel.Enum("Other", f.Built.Type("Int32"));
        other.MembersList.Add(new EnumMember("One", false, new LiteralExpression(ParsedSyntax.Expression("1"), 1, other.UnderlyingType!)));
        f.Register(other);
        var type = Declare(f, $"public {declaration}");

        EnumMemberBinder.BindAll(type, f.Builder);

        Assert.Empty(f.Diagnostics.Admitted);
        return type;
    }

    private static EnumType Declare(BindingFragments f, string text)
    {
        var syntax = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseEnumDeclaration);
        var type = new EnumType(syntax.Name.Lexeme, "Probe", f.Types, null, syntax);
        f.Register(type);
        new EnumTypeBuilder(f.Builder, f.Builder.Resolver).Build(type);
        return type;
    }
}