using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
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
            foreach(var (node, use) in BodyWalker.DescendantsAndSelf(replace.Value, new Use(replace, null), Use.Enter))
            {
                if(node is MemberAccessExpression access && Displaced(access, use.Target))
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

    internal static (TupleType Tuple, int Position)? AfterOpenPack(MemberAccessExpression access)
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
            || !tuple.ElementTypes.Take(position).Any(type => type is SpreadType { Operand: TypeParameter { PackLength: null } }))
        {
            return null;
        }

        return (tuple, position);
    }

    private static bool Displaced(MemberAccessExpression access, IMistType? target)
    {
        if(AfterOpenPack(access) is not (var tuple, var position))
        {
            return false;
        }

        if(TupleMemberNames.ClosedIndex(tuple, position) is not { } closed || closed == position)
        {
            return false;
        }

        if(target is null || TypeNameEmitter.TupleSlots(tuple)?.Count <= position)
        {
            return true;
        }

        var slot = TypeNameEmitter.Closed(target);
        return !EmittedType.IsRoot(OptionalUnion.InnerType(slot) ?? slot);
    }

    private readonly record struct Use(object Node, IMistType? Target)
    {
        public static Use Enter(object node, Use parent)
        {
            return new Use(node, node is MemberAccessExpression or TupleLiteralExpression ? parent.TargetFor((Expression)node) : null);
        }

        private IMistType? TargetFor(Expression value)
        {
            return Node switch
            {
                InterpolatedStringHole or IsPatternExpression { Pattern: TypeTestPattern or NegatedPattern { Operand: TypeTestPattern } } => UnknownType.Instance,
                ReplaceExpression replace when replace.Value == value => replace.Slot.Type,
                InvocationExpression call => Argument(call.Arguments, call.ParameterTypes, value),
                NewExpression creation => Argument(creation.Arguments, creation.ParameterTypes, value),
                TupleLiteralExpression tuple => Argument(tuple.Elements, tuple.ContextualSlots ?? TypeNameEmitter.TupleSlots(Target), value),
                ImplicitConversionExpression conversion => conversion.ParameterType ?? conversion.TargetType,
                CastExpression cast => cast.ParameterType ?? cast.TargetType,
                AsExpression converted => converted.TargetType,
                LambdaExpression { Type: IFunctionType function } => function.ReturnType,
                ReturnStatement { IsRef: false } returned => returned.TargetType,
                ArrayLiteralExpression array => array.ElementType,
                LocalDeclarationStatement local => local.Local.Type,
                AssignmentExpression assignment when assignment.Value == value => assignment.Target.Type,
                ObjectInitializerAssignment initializer => initializer.TargetType,
                _ => null,
            };
        }

        private static IMistType? Argument(IReadOnlyList<Expression> arguments, IReadOnlyList<IMistType>? types, Expression value)
        {
            for(var i = 0; types is not null && i < arguments.Count && i < types.Count; i++)
            {
                if(arguments[i] == value)
                {
                    return types[i];
                }
            }

            return null;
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
            && tuple.DeclaredIndex(found.Field, null) is { } index
            && tuple.ElementTypes[index] is SpreadType { Operand: TypeParameter pack }
                ? (pack, index, tuple)
                : null;
    }
}