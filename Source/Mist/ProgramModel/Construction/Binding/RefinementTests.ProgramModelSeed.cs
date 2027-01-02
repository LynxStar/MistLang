using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

internal interface IRefinementSteps
{
    object? Predicate(IRefinedType refined);
    IReadOnlyList<object>? Operands(object pattern);
    void Add(object pattern);
    object Conjoin(IRefinedType refined);
}

internal static class RefinementTests
{
    public static SyntaxNode? FirstEquality(SyntaxNode node)
    {
        if(node is EqualRelationalPatternPrimaryPatternNode)
        {
            return node;
        }

        foreach(var child in node.Children())
        {
            if(FirstEquality(child) is SyntaxNode found)
            {
                return found;
            }
        }

        return null;
    }

    public static bool Rebind(bool bound, bool scoped)
    {
        return bound && scoped;
    }

    public static object? Compose(IMistType tested, IRefinementSteps steps)
    {
        if(Unaliased(tested) is IRefinedType refined)
        {
            var own = steps.Predicate(refined);
            if(own is null)
            {
                return null;
            }

            if(Unaliased(refined.BaseType) is IRefinedType inner)
            {
                var beneath = Compose(inner, steps);
                if(beneath is null)
                {
                    return null;
                }

                Append(beneath, steps);
                Append(own, steps);
                return steps.Conjoin(refined);
            }

            return own;
        }

        return null;
    }

    private static IMistType Unaliased(IMistType subject)
    {
        if(subject is ITypeAlias alias && alias.AliasedType is IMistType target)
        {
            return Unaliased(target);
        }

        return subject;
    }

    private static void Append(object pattern, IRefinementSteps steps)
    {
        if(steps.Operands(pattern) is IReadOnlyList<object> parts)
        {
            for(var i = 0; i < parts.Count; i++)
            {
                steps.Add(parts[i]);
            }
        }
        else
        {
            steps.Add(pattern);
        }
    }
}