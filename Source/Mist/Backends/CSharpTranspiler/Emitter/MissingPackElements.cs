using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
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
        foreach(var (operand, _, _) in ExchangeDecision.Operands(expression))
        {
            if(operand is MemberAccessExpression { Member: FieldResult found, Receiver.Type: TupleType tuple } positional
                && tuple.ElementTypes.OfType<SpreadType>().Select(spread => spread.Operand).OfType<TypeParameter>().FirstOrDefault() is { } pack
                && tuple.DeclaredIndex(found.Field, null) is { } position
                && SpreadProjectionEmitter.Elements(tuple) is { } held && held.Count <= position)
            {
                Report(positional, pack, position, diagnostics);
            }
        }

        foreach(var named in Named(expression))
        {
            for(var at = named as MemberAccessExpression; at is not null; at = at.Receiver as MemberAccessExpression)
            {
                if(Projected(at) is { } element && IsMissing(element))
                {
                    Report(at, element.Pack, element.Index, diagnostics);
                }
            }
        }
    }

    private static void Report(Expression at, TypeParameter pack, int index, DiagnosticBag diagnostics)
    {
        using var emission = EmissionDiagnostics.Enter(diagnostics, at.Node);
        EmissionDiagnostics.RefuseOnce(ProgramModelDiagnostics.UnprovenPackIndex, new NameValue(pack.Name), new QuantityValue(index));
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

    private static bool IsMissing(PackElementType element)
    {
        return SpreadProjectionEmitter.Elements(new TupleType([new SpreadType(element.Pack)])) is { } held && held.Count <= element.Index;
    }
}