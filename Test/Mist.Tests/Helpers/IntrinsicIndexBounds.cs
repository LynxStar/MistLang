using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal static class IntrinsicIndexBounds
{
    public const string DomainDeclaration = "public type ZeroOrPositiveInt = int >= 0;";

    public static TypeAlias CreateDomain(HandBuiltRefinements h)
    {
        var syntax = ParsedSyntax.Parse(DomainDeclaration, MistParser.WithPositions.ParseTypeAliasDeclaration);
        return new TypeAlias("ZeroOrPositiveInt", "Standard", null, null, syntax)
        {
            AliasedType = h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 0, "ZeroOrPositiveInt"),
            Modifiers = DeclarationFragments.Public,
        };
    }

    public static RefinedType Close(HandBuiltRefinements h, ConstructedType sequence, string name)
    {
        var length = Assert.IsAssignableFrom<ConcreteType>(sequence.Definition).TypeParametersList[1];
        var domain = Assert.IsType<TypeAlias>(length.Domain);
        var nonnegative = Assert.IsType<RefinedType>(domain.AliasedType);
        var upper = h.Compare(nonnegative, ComparisonKind.LessThan, new TypeReferenceExpression(HandBuiltModel.Node(), length));
        var predicate = new ConjunctionPattern(HandBuiltModel.Node(), nonnegative, [upper]);
        var declaration = HandBuiltRefinements.RefinePattern(nonnegative, predicate, name);
        var argument = sequence.TypeArguments[1] is UnknownType
            ? h.Built.Interner.GetOrCreateUnknownValue(domain)
            : sequence.TypeArguments[1];
        return declaration.Close(nonnegative, new Dictionary<TypeParameter, IMistType> { [length] = argument });
    }

    public static void AssertClosedParameter(
        IndexExpression access, string name, IMistType integer)
    {
        var receiver = Assert.IsType<ConstructedType>(access.Receiver.Type);
        var length = Assert.IsAssignableFrom<ConcreteType>(receiver.Definition).TypeParametersList[1];
        var bounds = Assert.IsType<RefinedType>(access.ParameterType);
        Assert.Equal(name, bounds.Name);
        var nonnegative = Assert.IsType<RefinedType>(bounds.BaseType);
        Assert.Equal("ZeroOrPositiveInt", nonnegative.Name);
        Assert.Same(integer, nonnegative.BaseType);
        var domain = Assert.IsType<TypeAlias>(length.Domain);
        Assert.Equal("Standard.ZeroOrPositiveInt", domain.FullyQualifiedName);
        Assert.Same(nonnegative, domain.AliasedType);
        var lower = Assert.IsType<ComparisonPattern>(nonnegative.Predicate);
        Assert.Equal(ComparisonKind.GreaterThanOrEqual, lower.Kind);
        Assert.Same(integer, lower.NarrowedType);
        var zero = Assert.IsType<LiteralExpression>(lower.Bound);
        Assert.Same(integer, zero.Type);
        Assert.Equal(0, Assert.IsType<int>(zero.Value));

        var conjunction = Assert.IsType<ConjunctionPattern>(bounds.Predicate);
        var upper = Assert.IsType<ComparisonPattern>(Assert.Single(conjunction.Operands));
        Assert.Equal(ComparisonKind.LessThan, upper.Kind);
        Assert.Same(nonnegative, upper.NarrowedType);
        Assert.Same(length, Assert.IsType<TypeReferenceExpression>(upper.Bound).ReferencedType);
        Assert.Same(domain, upper.Bound.Type);
        var closing = Assert.Single(bounds.Closing);
        Assert.Same(length, closing.Key);
        if(receiver.TypeArguments[1] is UnknownType)
        {
            Assert.Same(domain, Assert.IsType<UnknownValueType>(closing.Value).Domain);
        }
        else
        {
            Assert.Same(receiver.TypeArguments[1], closing.Value);
        }
    }
}