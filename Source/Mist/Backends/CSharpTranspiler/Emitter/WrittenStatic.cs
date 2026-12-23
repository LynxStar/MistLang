using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class WrittenStatic
{
    public static Expression Of(Expression reference)
    {
        return reference switch
        {
            FieldReferenceExpression { Through: { } access } => access,
            PropertyReferenceExpression { Through: { } access } => access,
            _ => reference,
        };
    }
}