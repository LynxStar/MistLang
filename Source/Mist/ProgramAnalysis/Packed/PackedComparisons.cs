using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Packed;

internal static class PackedComparisons
{
    public static void Analyze(AnalysisContext context)
    {
        IReadOnlyList<MemberClosing>? calls = null;
        var cache = new Dictionary<(IMistType Type, OperatorKind Kind), string?>();
        foreach(var comparison in context.Nodes.OfType<BinaryExpression>().Where(comparison => comparison.Operator is null
            && comparison.OperatorKind is BinaryOperatorKind.Equal or BinaryOperatorKind.NotEqual
            && PackedStorage.Compares(comparison.Left.Type, comparison.Right.Type)))
        {
            check(comparison, comparison.Left.Type);
            if(TypeParameterOccurrences.In(comparison.Left.Type).Count == 0)
            {
                continue;
            }

            calls ??= ClosingSurvey.Callables(context);
            foreach(var call in calls.Where(call => ReferenceEquals(call.Target, context.ScopeOf(comparison))))
            {
                check(comparison, PackedGenericCasts.Close(comparison.Left.Type, call.Substitution));
            }

            foreach(var use in context.Model.ClosedTypes)
            {
                if(use.Type is ConstructedType closing && ReferenceEquals(closing.Definition, context.OwnerOf(comparison)))
                {
                    check(comparison, PackedGenericCasts.Close(comparison.Left.Type, TypeSubstitution.ForReceiver(closing)));
                }
            }
        }

        void check(BinaryExpression comparison, IMistType type)
        {
            var kind = comparison.OperatorKind == BinaryOperatorKind.Equal ? OperatorKind.EqualEqual : OperatorKind.NotEqual;
            if(!cache.TryGetValue((type, kind), out var reason))
            {
                reason = Refusal(type, context.Model.TypeInterner, kind);
                cache[(type, kind)] = reason;
            }

            if(reason is not null && !context.HasReported(comparison.Node))
            {
                context.Report(ProgramAnalysisDiagnostics.InvalidPackedStorage, comparison.Node, [comparison], new TextValue(reason));
            }
        }
    }

    internal static string? Refusal(IMistType type, TypeInterner interner, OperatorKind kind = OperatorKind.EqualEqual)
    {
        if(!PackedStorage.IsPacked(type) || HasExactOperator(type, kind))
        {
            return null;
        }

        if(kind == OperatorKind.NotEqual && HasExactOperator(type, OperatorKind.EqualEqual))
        {
            return null;
        }

        return Parts(PackedShape.Of(type), interner);
    }

    private static string? Parts(PackedShape shape, TypeInterner interner)
    {
        foreach(var part in shape.Parts ?? [])
        {
            var type = part.Shape.Type;
            var operand = OperatorAdmissibility.Underlying(type);
            var declaration = (operand as ConstructedType)?.Definition ?? operand;
            var (selected, _) = OperatorSelection.Select(OperatorKind.EqualEqual, [type, type], constants: null, interner, declaration);
            if(PackedStorage.IsPacked(type) && !HasExactOperator(type, OperatorKind.EqualEqual))
            {
                selected = null;
            }

            if(selected is { Declaration.Modifiers.IsIntrinsic: false })
            {
                if(PackedStorage.Unwrap(selected.ReturnType).FullyQualifiedName is not ("Standard.Boolean" or "System.Boolean"))
                {
                    return $"Packed component '{part.Name}' of type '{TypeDisplay.Mist(type)}' declares an equality operator that does not return Boolean";
                }
            }
            else if(Parts(part.Shape, interner) is { } reason)
            {
                return reason;
            }
        }

        return null;
    }

    private static bool HasExactOperator(IMistType type, OperatorKind kind)
    {
        type = PackedStorage.Unwrap(type);
        var declaration = (type as ConstructedType)?.Definition ?? type;
        var closing = TypeSubstitution.ForReceiver(type as ConstructedType);
        return declaration is StructType owner && owner.OperatorsList.Exists(op => op.Kind == kind && op.ParametersList.Count == 2
            && op.ParametersList.All(parameter => TypeIdentity.Same(closing.Apply(parameter.Type, interner: null), type)));
    }
}