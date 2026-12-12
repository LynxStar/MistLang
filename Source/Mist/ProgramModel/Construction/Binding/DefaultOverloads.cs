using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

internal static class DefaultOverloads
{
    public static List<IMistType> TiedClosings<T>(IReadOnlyList<T> candidates) where T : class, IOverload
    {
        var closings = new List<IMistType>();
        foreach(var candidate in candidates)
        {
            if(candidate is not Method { DefaultClosing: { } closing })
            {
                return [];
            }

            if(!closings.Exists(other => ContextKeys.Same(other, closing)))
            {
                closings.Add(closing);
            }
        }

        return closings;
    }

    public static ErrorExpression? Refusal(
        SyntaxNode node, MethodGroupExpression group, IReadOnlyList<Method> tied, IReadOnlyList<Expression> arguments)
    {
        if(tied.Count < 2)
        {
            return null;
        }

        var closings = TiedClosings(tied);
        if(closings.Count < 2)
        {
            return null;
        }

        var children = new List<Expression> { group };
        children.AddRange(arguments);
        return new ErrorExpression(node, children)
        {
            ClosingAmbiguity = children.Any(PriorFailure.Of)
                ? null
                : new ClosingAmbiguity(group.MemberName, group.Receiver?.Type, closings),
        };
    }
}