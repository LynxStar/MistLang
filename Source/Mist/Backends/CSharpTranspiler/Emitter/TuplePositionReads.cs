using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A numbered read past an open pack, whose element C# types by the declaration's own parameters while the tree
/// around it was bound to one closing of them. A read of a written element has one type in both and is left alone.
/// </summary>
internal static class TuplePositionReads
{
    public static string? Retyped(MemberAccessExpression access)
    {
        return access is { IsConditional: false, Member: FieldResult { Field.Type: TuplePositionType position }, Type: not TuplePositionType }
            && TypeNameEmitter.Emit(access.Type) is var element && element != TypeNameEmitter.Emit(position)
                ? element
                : null;
    }

    public static string? Test(BinaryExpression binary)
    {
        if(binary is not { OperatorKind: BinaryOperatorKind.Equal, Left: TypeLiteralExpression { ReferencedType: TuplePositionType position }, Right: TypeLiteralExpression { ReferencedType: var element } })
        {
            return null;
        }

        var (held, tested) = (TypeNameEmitter.EmitUnannotated(position), TypeNameEmitter.EmitUnannotated(element));
        return held == tested ? "true"
            : TypeParameterOccurrences.In(element).Count > 0 ? "false"
            : $"typeof({held}) == typeof({tested})";
    }

    public static bool IsPlace(Expression expression)
    {
        return !QueriedValues.IsWithin && expression switch
        {
            IndexExpression { Indexer: null, Slice: null } index => Indexability.ArrayElement(BodyEmitter.Unaliased(index.Receiver.Type)) is not null,
            ThisExpression or LocalReferenceExpression => true,
            FieldReferenceExpression { Field.Modifiers.IsReadonly: var isReadonly } => !isReadonly,
            MemberAccessExpression { IsConditional: false, Member: FieldResult { Field.Modifiers.IsReadonly: false }, Receiver: var receiver } =>
                receiver.Type is ClassType or ConstructedType { Definition: ClassType } || IsPlace(receiver),
            _ => false,
        };
    }
}