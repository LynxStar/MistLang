using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis.Ownership;

internal static class ReportOperand
{
    public static string? Name(object at)
    {
        return at is Expression value ? NameOf(Operands.Unwrapped(value)) : null;
    }

    private static string? NameOf(Expression expression)
    {
        return expression switch
        {
            LocalReferenceExpression named => named.Local.Name,
            ThisExpression => "this",
            FieldReferenceExpression named => named.Field.Name,
            BackingFieldReferenceExpression named => named.Property.Name,
            PropertyReferenceExpression named => named.Property.Name,
            MemberAccessExpression { Member: FieldResult found } access => MemberOf(access, found.Field.Name),
            MemberAccessExpression { Member: PropertyResult found } access => MemberOf(access, found.Property.Name),
            ExtensionPropertyAccessExpression access when Name(access.Receiver) is { } receiver => $"{receiver}.{access.Property.Name}",
            _ => null,
        };
    }

    private static string MemberOf(MemberAccessExpression access, string member)
    {
        return Name(access.Receiver) is { } receiver ? receiver + (access.IsConditional ? "?." : ".") + member : member;
    }
}