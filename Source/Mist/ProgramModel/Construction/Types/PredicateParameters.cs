using Mist.Generated;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramModel.Construction.Types;

/// <summary>
/// Reads from syntax what <see cref="Binding.TypeSubstitution.NamedDependents"/> reads from the bound predicate,
/// so the two must name the same parameters.
/// </summary>
internal static class PredicateParameters
{
    public static IReadOnlyList<TypeParameter> Of(SyntaxNode predicate, MistType declaring)
    {
        return [.. Bounds(predicate).Select(LoneName).OfType<string>().Select(name => Named(name, declaring)).OfType<TypeParameter>().Distinct()];
    }

    private static IEnumerable<SyntaxNode> Bounds(SyntaxNode node)
    {
        return node switch
        {
            LessThanRelationalPatternPrimaryPatternNode less => [less.Constant],
            GreaterThanRelationalPatternPrimaryPatternNode greater => [greater.Constant],
            LessThanOrEqualRelationalPatternPrimaryPatternNode lessOrEqual => [lessOrEqual.Constant],
            GreaterThanOrEqualRelationalPatternPrimaryPatternNode greaterOrEqual => [greaterOrEqual.Constant],
            PrimaryPatternNode and not ParenthesizedPatternPrimaryPatternNode => [],
            _ => node.Children().Where(child => child is not null).SelectMany(Bounds),
        };
    }

    private static string? LoneName(SyntaxNode bound)
    {
        var node = bound;

        while(node is not null and not IdentifierExpressionPrimaryNode)
        {
            if(node is LambdaFormExpressionNode or (RangeNode and not NonRangeRangeNode)
                or (UnaryNode and not PostfixExpressionUnaryNode) or (PrimaryNode and not ParenthesizedExpressionPrimaryNode))
            {
                return null;
            }

            var children = node.Children().Where(child => child is not null).Take(2).ToList();
            node = children.Count == 1 ? children[0] : null;
        }

        return (node as IdentifierExpressionPrimaryNode)?.Name.Lexeme;
    }

    private static TypeParameter? Named(string name, MistType declaring)
    {
        for(var owner = declaring; owner is not null; owner = owner.DeclaringType)
        {
            if((owner as IHasTypeParameters)?.TypeParametersList.Find(parameter => parameter.Name == name) is { } found)
            {
                return found is { IsDependent: true, IsPack: false } ? found : null;
            }
        }

        return null;
    }
}