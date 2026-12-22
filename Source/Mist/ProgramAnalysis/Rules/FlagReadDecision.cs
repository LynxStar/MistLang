using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis.Rules;

internal static class FlagReadDecision
{
    public static bool NamesNoFlag(Expression flags)
    {
        return flags switch
        {
            FlagsLiteralExpression literal => literal.Elements.Count == 0,
            MemberAccessExpression { Member: EnumMemberResult { Member: var member } } => FlagSet.HasNoFlag(member),
            _ => false,
        };
    }

    public static string Spelled(Expression receiver)
    {
        return IsNamed(receiver) ? RefinementFindings.Display(receiver) : "x";
    }

    private static bool IsNamed(Expression receiver)
    {
        return receiver switch
        {
            LocalReferenceExpression or FieldReferenceExpression or PropertyReferenceExpression or ThisExpression or TypeReferenceExpression => true,
            MemberAccessExpression access => IsNamed(access.Receiver),
            _ => false,
        };
    }
}