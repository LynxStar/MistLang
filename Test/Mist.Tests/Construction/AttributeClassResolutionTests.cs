using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

/// <summary>
/// The attributes spec adopts the C# suffix convention: <c>[Mark]</c> may name <c>Mark</c> or
/// <c>MarkAttribute</c>, and only a class deriving from <c>System.Attribute</c> counts. Argument values
/// follow its Requirement 4.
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

        Assert.Same(mark, Apply($"[{written}]").AttributeType);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ANameNeitherSpellingDeclares_IsReportedOnceAsTheWrittenName()
    {
        var applied = Apply("[Missing]");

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

        Assert.Same(suffixed, Apply("[Range]").AttributeType);
    }

    [Fact]
    public void ABaseMerelyNamedAttribute_DoesNotMakeTheSuffixedClassAnAttribute()
    {
        _ = Declare(Class("Range"));
        var lookalike = Declare(Class("RangeAttribute", Class("Attribute")));

        Assert.NotSame(lookalike, Apply("[Range]").AttributeType);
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
        var attribute = typeArguments.Length == 0 ? "[Typed]" : $"[Typed<{string.Join(", ", typeArguments)}>]";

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
        _ = GenericDefaultShapes.Constructor(Declare(Class("ProxyAttribute", attributeBase)), f.Built.Type("Type"));
        var list = Declare(Generic("List<>", null, "T"));
        var attribute = "[Proxy(List<Int32>, Target = List<String>)]";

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

        var applied = Apply("[Proxy(Missing<Int32>)]");

        _ = Assert.IsType<ErrorExpression>(Assert.Single(applied.PositionalArguments));
        Assert.Same(ProgramModelDiagnostics.UnresolvedType, Assert.Single(f.Diagnostics.ToImmutableArray()).Descriptor);
    }

    [Fact]
    public void AnOrdinaryArgumentKeepsItsValueShape_ATypeNameBecomingATypeValue()
    {
        _ = GenericDefaultShapes.Constructor(Declare(Class("ProxyAttribute", attributeBase)), f.Built.Type("Int32"), f.Built.Type("Type"));
        var widget = Declare(Class("Widget"));
        var attribute = "[Proxy(7, Widget, Target = Widget)]";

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

    [Fact]
    public void AFailedDeclarationPassStopsDeferringTheAttributesAfterIt()
    {
        var mark = Declare(Class("MarkAttribute", attributeBase));

        _ = Assert.Throws<InvalidOperationException>(() => f.Builder.Attributes.Defer(() => throw new InvalidOperationException()));

        Assert.Same(mark, Apply("[Mark]").AttributeType);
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

    private DeclaredAttribute Apply(string text)
    {
        var applied = new List<DeclaredAttribute>();
        f.Builder.Attributes.Build([ParsedSyntax.Parse(text, MistParser.WithPositions.ParseAttributeList)], applied, f.Types);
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
}