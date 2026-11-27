using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Whether code reaches the enclosing member's <c>this</c>: by naming it, an instance field or property, or an
/// instance member through it, or by calling or naming a non-static local function whose body does.
/// </summary>
internal static class ThisReach
{
    public static bool Reaches(object node)
    {
        return Reaches(node, new HashSet<Method>(ReferenceEqualityComparer.Instance));
    }

    private static bool Reaches(object node, HashSet<Method> entered)
    {
        foreach(var inner in BodyWalker.DescendantsAndSelf(node))
        {
            if(ThisEscapes.ReachesThis(inner, self: null)
                || inner is FunctionReferenceExpression { Receiver: null, Method: { Modifiers.IsStatic: false, DeclaringType: not null } })
            {
                return true;
            }

            if(LocalFunction(inner) is { Body: { } body } function && entered.Add(function) && Reaches(body, entered))
            {
                return true;
            }
        }

        return false;
    }

    private static Method? LocalFunction(object node)
    {
        var method = node switch
        {
            InvocationExpression { Method: { } called } => called,
            FunctionReferenceExpression { Receiver: null } reference => reference.Method,
            _ => null,
        };

        return method is { DeclaringType: null, DeclaringBlock: null, Modifiers.IsStatic: false } ? method : null;
    }
}