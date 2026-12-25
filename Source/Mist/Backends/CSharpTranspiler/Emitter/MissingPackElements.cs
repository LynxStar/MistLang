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
        foreach(var (at, pack, index) in Named(expression).SelectMany(Of))
        {
            using var emission = EmissionDiagnostics.Enter(diagnostics, at.Node);
            EmissionDiagnostics.RefuseOnce(ProgramModelDiagnostics.UnprovenPackIndex, new NameValue(pack.Name), new QuantityValue(index));
        }
    }

    public static IEnumerable<(Expression At, TypeParameter Pack, int Index)> Of(Expression path)
    {
        for(var at = path as MemberAccessExpression; at is not null; at = at.Receiver as MemberAccessExpression)
        {
            if((Projected(at) ?? Positional(at)) is var (pack, index, held) && SpreadProjectionEmitter.Elements(held)?.Count <= index)
            {
                yield return (at, pack, index);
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

    private static (TypeParameter Pack, int Index, TupleType Held)? Projected(MemberAccessExpression access)
    {
        var declared = access.Member switch
        {
            FieldResult { Field: { StorageSource: not null } field } => field.Type,
            PropertyResult { Property: { StorageSource: not null } property } => property.Type,
            _ => null,
        };

        return declared is PackElementType && TypeNameEmitter.Closed(declared) is PackElementType element
            ? (element.Pack, element.Index, new TupleType([new SpreadType(element.Pack)]))
            : null;
    }

    private static (TypeParameter Pack, int Index, TupleType Held)? Positional(MemberAccessExpression access)
    {
        return access is { Member: FieldResult found, Receiver.Type: TupleType tuple }
            && tuple.ElementTypes.OfType<SpreadType>().Select(spread => spread.Operand).OfType<TypeParameter>().FirstOrDefault() is { } pack
            && tuple.DeclaredIndex(found.Field, null) is { } index
                ? (pack, index, tuple)
                : null;
    }
}