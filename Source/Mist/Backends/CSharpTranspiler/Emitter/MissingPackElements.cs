using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// Refuses a body that names <c>Item1</c> of a pack of unknown length in a closing whose pack is too short to hold it.
/// Only emission knows every closing, and refusing the body at its declaration would refuse the closings that do hold it.
/// </summary>
internal static class MissingPackElements
{
    public static void Refuse(Expression expression, DiagnosticBag diagnostics)
    {
        foreach(var named in Named(expression))
        {
            for(var at = named as MemberAccessExpression; at is not null; at = at.Receiver as MemberAccessExpression)
            {
                if(Projected(at) is { } element && IsMissing(element))
                {
                    using var emission = EmissionDiagnostics.Enter(diagnostics, at.Node);
                    EmissionDiagnostics.RefuseOnce(ProgramModelDiagnostics.UnprovenPackIndex, new NameValue(element.Pack.Name), new QuantityValue(element.Index));
                }
            }
        }
    }

    private static IEnumerable<Expression> Named(Expression expression)
    {
        return expression switch
        {
            MemberAccessExpression access => [access],
            AssignmentExpression assignment => [assignment.Target],
            CompoundAssignmentExpression compound => [compound.Target],
            _ => ExchangeDecision.Operands(expression).Select(operand => operand.Operand),
        };
    }

    private static PackElementType? Projected(MemberAccessExpression access)
    {
        var declared = access.Member switch
        {
            FieldResult { Field: { StorageSource: not null } field } => field.Type,
            PropertyResult { Property: { StorageSource: not null } property } => property.Type,
            _ => null,
        };

        return declared is PackElementType ? TypeNameEmitter.Closed(declared) as PackElementType : null;
    }

    internal static bool IsMissing(IMistType type)
    {
        return type is PackElementType element
            && SpreadProjectionEmitter.Elements(element.Projection ?? new TupleType([new SpreadType(element.Pack)])) is { } held && held.Count <= element.Index;
    }
}