using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

/// <summary>
/// The C# suffix convention the attributes spec adopts: <c>[Mark]</c> may name <c>Mark</c> or
/// <c>MarkAttribute</c>, only a class deriving from <c>System.Attribute</c> counts, and a generic
/// attribute is looked up at the arity it is written with. Arguments keep the value shape the
/// attributes spec's Requirement 4 gives them: a written type is a type literal, a constant stays a constant.
/// </summary>
[Trait("Tier", "2")]
public sealed class AttributeClassResolutionTests
{
    private readonly BindingFragments f = new();
    private readonly ClassType attributeBase = new("Attribute", "System", new Scope(null), null, null);

    [Theory]
    [InlineData("Mark")]
    [InlineData("MarkAttribute")]
    public void EitherSpellingReachesTheOnlyAttributeClass(string written)
    {
        var mark = Declare(Class("MarkAttribute", attributeBase));

        Assert.Same(mark, Apply(Attribute(written)).AttributeType);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ANameNeitherSpellingDeclares_IsReportedOnceAsTheWrittenName()
    {
        var applied = Apply(Attribute("Missing"));

        Assert.Same(ErrorType.Instance, applied.AttributeType);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Same(ProgramModelDiagnostics.UnresolvedType, diagnostic.Descriptor);
        Assert.Equal("The type 'Missing' could not be found.", diagnostic.Message);
    }

    [Fact]
    public void ASuffixedClassDerivingFromAttributeThroughAnIntermediateBase_BeatsAWrittenNonAttribute()
    {
        _ = Declare(Class("Range"));
        var suffixed = Declare(Class("RangeAttribute", Class("ValidationAttribute", attributeBase)));

        Assert.Same(suffixed, Apply(Attribute("Range")).AttributeType);
    }

    [Fact]
    public void ABaseMerelyNamedAttribute_DoesNotMakeTheSuffixedClassAnAttribute()
    {
        _ = Declare(Class("Range"));
        var lookalike = Declare(Class("RangeAttribute", Class("Attribute")));

        Assert.NotSame(lookalike, Apply(Attribute("Range")).AttributeType);
    }

    [Theory]
    [InlineData(new string[0], "TypedAttribute")]
    [InlineData(new[] { "Int32" }, "TypedAttribute<>")]
    [InlineData(new[] { "Int32", "String" }, "TypedAttribute<,>")]
    public void AGenericAttributeResolvesAtTheArityItIsWrittenWith(string[] typeArguments, string definitionName)
    {
        var definitions = new[]
        {
            Declare(Generic("TypedAttribute", attributeBase)),
            Declare(Generic("TypedAttribute<>", attributeBase, "T")),
            Declare(Generic("TypedAttribute<,>", attributeBase, "T", "U")),
        };
        var attribute = Attribute("Typed");
        attribute.TypeArgs = typeArguments.Length == 0 ? null : BindingFragments.TypeArguments(typeArguments);

        var applied = Apply(attribute).AttributeType;

        var expected = definitions.Single(definition => definition.Name == definitionName);
        if(typeArguments.Length == 0)
        {
            Assert.Same(expected, applied);
        }
        else
        {
            var constructed = Assert.IsType<ConstructedType>(applied);
            Assert.Same(expected, constructed.Definition);
            Assert.Equal(typeArguments, constructed.TypeArguments.Select(argument => argument.Name));
        }

        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AGenericTypeLiteralArgument_IsATypeValueOfTheConstructedType()
    {
        _ = Declare(Class("ProxyAttribute", attributeBase));
        var list = Declare(Generic("List<>", null, "T"));
        var attribute = Attribute("Proxy", Positional(GenericLiteral("List", "Int32")), Named("Target", GenericLiteral("List", "String")));

        var applied = Apply(attribute);

        AssertTypeValue(list, "Int32", Assert.Single(applied.PositionalArguments));
        var (name, value) = Assert.Single(applied.NamedArguments);
        Assert.Equal("Target", name);
        AssertTypeValue(list, "String", value);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AGenericTypeLiteralNamingNoType_IsAnErrorValueWithItsOwnDiagnostic()
    {
        _ = Declare(Class("ProxyAttribute", attributeBase));

        var applied = Apply(Attribute("Proxy", Positional(GenericLiteral("Missing", "Int32"))));

        _ = Assert.IsType<ErrorExpression>(Assert.Single(applied.PositionalArguments));
        Assert.Same(ProgramModelDiagnostics.UnresolvedType, Assert.Single(f.Diagnostics.ToImmutableArray()).Descriptor);
    }

    [Fact]
    public void AnOrdinaryArgumentKeepsItsValueShape_ATypeNameBecomingATypeValue()
    {
        _ = Declare(Class("ProxyAttribute", attributeBase));
        var widget = Declare(Class("Widget"));
        var attribute = Attribute("Proxy",
            Positional(MistPropertyGenerator.MakeIntLiteral("7")),
            Positional(BindingFragments.Expression(BindingFragments.Identifier("Widget"))),
            Named("Target", BindingFragments.Expression(BindingFragments.Identifier("Widget"))));

        var applied = Apply(attribute);

        Assert.Equal(2, applied.PositionalArguments.Count);
        var constant = Assert.IsType<LiteralExpression>(applied.PositionalArguments[0]);
        Assert.Equal(7L, Convert.ToInt64(constant.Value));
        Assert.Same(f.Built.Type("Int32"), constant.Type);
        AssertTypeValue(widget, applied.PositionalArguments[1]);
        var (name, value) = Assert.Single(applied.NamedArguments);
        Assert.Equal("Target", name);
        AssertTypeValue(widget, value);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private void AssertTypeValue(ClassType definition, string argument, Expression value)
    {
        var literal = Assert.IsType<TypeLiteralExpression>(value);
        var constructed = Assert.IsType<ConstructedType>(literal.ReferencedType);
        Assert.Same(definition, constructed.Definition);
        Assert.Equal(argument, Assert.Single(constructed.TypeArguments).Name);
        Assert.Same(f.Built.Type("Type"), literal.Type);
    }

    private void AssertTypeValue(ClassType referenced, Expression value)
    {
        var literal = Assert.IsType<TypeLiteralExpression>(value);
        Assert.Same(referenced, literal.ReferencedType);
        Assert.Same(f.Built.Type("Type"), literal.Type);
    }

    private DeclaredAttribute Apply(AttributeNode attribute)
    {
        var applied = new List<DeclaredAttribute>();
        f.Builder.Attributes.Build([new AttributeListNode { Attribute = attribute }], applied, f.Types);
        return Assert.Single(applied);
    }

    private ClassType Declare(ClassType type)
    {
        f.Types.DeclareTopLevelType(type.Name, type);
        return type;
    }

    private static ClassType Class(string name, ClassType? baseType = null)
    {
        return new ClassType(name, "Probe", new Scope(null), null, null) { BaseType = baseType };
    }

    private static ClassType Generic(string name, ClassType? baseType, params string[] parameters)
    {
        var type = Class(name, baseType);
        foreach(var parameter in parameters)
        {
            type.TypeParametersList.Add(new TypeParameter(parameter, type.TypeParametersList.Count, type.Scope, type));
        }

        return type;
    }

    private static AttributeNode Attribute(string name, params AttributeArgumentNode[] arguments)
    {
        var attribute = BindingFragments.At<AttributeNode>();
        attribute.Name = BindingFragments.Name(name);
        if(arguments.Length > 0)
        {
            attribute.Arguments = new AttributeArgumentsNode
            {
                ArgList = new AttributeArgumentListNode { AttributeArgument = arguments[0], AttributeArguments = [.. arguments.Skip(1)] },
            };
        }

        return attribute;
    }

    private static PositionalAttributeArgumentAttributeArgumentNode Positional(ExpressionNode value)
    {
        return Positional(new RegularExpressionAttributeExpressionNode { Expr = value });
    }

    private static PositionalAttributeArgumentAttributeArgumentNode Positional(AttributeExpressionNode value)
    {
        return new PositionalAttributeArgumentAttributeArgumentNode { Value = value };
    }

    private static NamedAttributeArgumentAttributeArgumentNode Named(string name, ExpressionNode value)
    {
        return Named(name, new RegularExpressionAttributeExpressionNode { Expr = value });
    }

    private static NamedAttributeArgumentAttributeArgumentNode Named(string name, AttributeExpressionNode value)
    {
        return new NamedAttributeArgumentAttributeArgumentNode { Name = BindingFragments.Token(name), Value = value };
    }

    private static GenericTypeLiteralExpressionAttributeExpressionNode GenericLiteral(string name, string argument)
    {
        var literal = BindingFragments.At<GenericTypeLiteralExpressionAttributeExpressionNode>();
        literal.Name = BindingFragments.Name(name);
        literal.TypeArgs = BindingFragments.TypeArguments(argument);
        return literal;
    }
}