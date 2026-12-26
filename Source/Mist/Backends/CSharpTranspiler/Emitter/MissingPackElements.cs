using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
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
        if(expression is ReplaceExpression { IsTake: false } replace)
        {
            for(var access = Operands.Unwrapped(replace.Value) as MemberAccessExpression; access is not null; access = access.Receiver as MemberAccessExpression)
            {
                if(Displaced(access, replace))
                {
                    using var location = EmissionDiagnostics.Enter(diagnostics, access.Node);
                    EmissionDiagnostics.RefuseOnce(ProgramAnalysisDiagnostics.ExchangeOperandNotALocation, new EnumValue("replace"),
                        new NameValue($"element '{access.MemberName}', which depends on a pack of unknown length"), new EnumValue("=:"));
                }
            }
        }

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

    private static bool Displaced(MemberAccessExpression access, ReplaceExpression replace)
    {
        var (source, position) = access.Member switch
        {
            FieldResult { Field: { StorageSource: { } field, StorageElementIndex: int index } } => (field.Type, index),
            PropertyResult { Property: { StorageSource: { } property, StorageElementIndex: int index } } => (property.Type, index),
            _ => default,
        };

        if(source is null || position <= 0 || access.Receiver.Type is not ConstructedType receiver
            || TypeSubstitution.ForReceiver(receiver).Apply(source, interner: null) is not TupleType tuple
            || position >= tuple.ElementTypes.Count || tuple.ElementTypes[position] is SpreadType
            || !tuple.ElementTypes.Take(position).Any(type => type is SpreadType { Operand: TypeParameter { PackLength: null } })
            || TupleMemberNames.ClosedIndex(tuple, position) is not { } closed || closed == position)
        {
            return false;
        }

        var slot = TypeNameEmitter.Closed(replace.Slot.Type);
        var boxesElement = EmittedType.IsRoot(OptionalUnion.InnerType(slot) ?? slot)
            && ReferenceEquals(Operands.Unwrapped(replace.Value), access);
        return !boxesElement || TypeNameEmitter.TupleSlots(tuple)?.Count <= position;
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
        if(access.Member is FieldResult { TuplePosition: { } position })
        {
            return position.Shape.ElementTypes.Take(position.Index).OfType<SpreadType>()
                .Select(spread => spread.Operand).OfType<TypeParameter>().FirstOrDefault(pack => pack.PackLength is null) is { } open
                ? (open, position.Index, position.Shape)
                : null;
        }

        return access is { Member: FieldResult found, Receiver.Type: TupleType tuple }
            && tuple.DeclaredIndex(found.Field, null) is { } index
            && tuple.ElementTypes[index] is SpreadType { Operand: TypeParameter pack }
                ? (pack, index, tuple)
                : null;
    }
}