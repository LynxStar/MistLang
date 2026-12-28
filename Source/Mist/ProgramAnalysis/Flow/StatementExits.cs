using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// Whether evaluating an operand can leave its statement, by a throw or a propagated failure. A kind that only
/// combines its parts is answered by them, since the walk visits each part too. An array index and an array size
/// are parts of that kind: their bounds are proven before the program runs. An initializer may build its own type
/// again, so one that builds anything counts as leaving and is not followed.
/// </summary>
internal static class StatementExits
{
    public static bool CanLeave(FlowGraphs flowGraphs, Expression operand, ProvenOffsets offsets)
    {
        var nodes = PurityJudge.ScopeNodes(operand).ToList();
        var bounded = nodes.OfType<IndexExpression>().Where(index => Lengths.IsSized(index.Receiver.Type)).SelectMany(BoundsOf).ToHashSet(ReferenceEqualityComparer.Instance);
        return nodes.Any(node => !bounded.Contains(node) && Leaves(flowGraphs, node, offsets));
    }

    public static bool Propagates(ObjectInitializerAssignment entry)
    {
        return PurityJudge.ScopeNodes(entry).Any(node => node is ResultPropagationExpression);
    }

    /// <summary>
    /// Whether evaluating the node itself, its parts having been evaluated in steps of their own, always goes on to the
    /// next step. A propagation counts, because the graph follows its failure as a path. An operator that is not named
    /// may compare with code of the operands' types, so only a logical one or one between enums is known to run none.
    /// </summary>
    public static bool OnlyCombines(Expression evaluated)
    {
        return evaluated switch
        {
            BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr, Operator: null } => true,
            BinaryExpression { Operator: null, Left.Type: var left, Right.Type: var right } => EnumClosings.Declared(left) is not null && EnumClosings.Declared(right) is not null,
            BinaryExpression { Operator: { } op } => op.Modifiers.IsIntrinsic,
            UnaryExpression { OperatorKind: UnaryOperatorKind.LogicalNot or UnaryOperatorKind.Negate, Operator: var op } => op is null or { Modifiers.IsIntrinsic: true },
            ImplicitConversionExpression { Operator: var op } => op is null or { Modifiers.IsIntrinsic: true },
            CastExpression { Operator: null, LookupParameterType: null, AmbiguousOperators.Count: 0 } or CastExpression { Operator.Modifiers.IsIntrinsic: true } => true,
            IsPatternExpression test => !RunsCode(test.Pattern),
            SwitchExpression choice => !choice.Arms.Any(arm => RunsCode(arm.Pattern)),
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false } or EnumMemberResult } => true,
            ResultConstructionExpression or ResultIdentityExpression or ResultPropagationExpression or ElementReadExpression => true,
            _ => false,
        };
    }

    private static bool RunsCode(Pattern pattern)
    {
        return PurityJudge.ScopeNodes(pattern).Any(part => part switch
        {
            PropertySubpattern subpattern => PatternCalls.GetterOf(subpattern) is not null,
            ListPattern list => PatternCalls.Of(list).Any(),
            TypeTestPattern { Refinement: { } refinement } => RunsCode(refinement),
            _ => false,
        });
    }

    private static IEnumerable<object> BoundsOf(IndexExpression index)
    {
        return (index.Index is RangeExpression range ? new object?[] { range, range.Start, range.End } : [index.Index])
            .Where(bound => bound is RangeExpression or UnaryExpression { OperatorKind: UnaryOperatorKind.FromEnd }).OfType<object>();
    }

    private static bool Leaves(FlowGraphs flowGraphs, object node, ProvenOffsets offsets)
    {
        return node switch
        {
            UnaryExpression { OperatorKind: UnaryOperatorKind.FromEnd, Operator: null or { Modifiers.IsIntrinsic: true }, Operand: var offset } => !offsets.Contains(flowGraphs, offset),
            RangeExpression range => new[] { range.Start, range.End }.OfType<Expression>().Any(bound => !RangeBound.IsIndex(bound.Type) && !offsets.Contains(flowGraphs, bound)),
            BinaryExpression { Operator: null or { Modifiers.IsIntrinsic: true } } or UnaryExpression { Operator: null or { Modifiers.IsIntrinsic: true } }
                or CompoundAssignmentExpression { Operator: null or { Modifiers.IsIntrinsic: true } } => false,
            ImplicitConversionExpression { Operator: null or { Modifiers.IsIntrinsic: true } } or CastExpression { Operator: null or { Modifiers.IsIntrinsic: true } } => false,
            FieldReferenceExpression or MemberAccessExpression { Member: FieldResult or EnumMemberResult } => false,
            CoalesceExpression or SwitchExpression or IsPatternExpression or AnonymousObjectExpression or ArrayLiteralExpression
                or FlagsLiteralExpression or FlagReadExpression or FlagChangeExpression or RegexLiteralExpression or FunctionReferenceExpression
                or AsyncBlockExpression or AsyncExpression { IsLift: true } => false,
            ResultConstructionExpression or ResultIdentityExpression or ReplaceExpression or SwapExpression or SpreadSourceExpression or SpreadSourceReadExpression
                or ElementReadExpression or BackingFieldReferenceExpression => false,
            ObjectInitializerAssignment entry => entry.Member is not (FieldResult or PropertyResult { Property.Setter.IsAuto: true }),
            AsExpression { Refinement: var refinement } => refinement is not null && PurityJudge.ScopeNodes(refinement).Any(part => Leaves(flowGraphs, part, offsets)),
            TypeTestPattern { Refinement: { } refinement } => PurityJudge.ScopeNodes(refinement).Any(part => Leaves(flowGraphs, part, offsets)),
            PropertySubpattern subpattern => PatternCalls.GetterOf(subpattern) is not null,
            ListPattern list => PatternCalls.Of(list).Any(),
            InterpolatedStringExpression text => text.Parts.Any(part => part is InterpolatedStringHole),
            AssignmentExpression assignment => LocalLifetimes.IsTracked(flowGraphs, SourceWrite.Of(assignment).Target.Type),
            IndexExpression index => !Lengths.IsSized(index.Receiver.Type),
            SpreadExpression spread => spread.Operand.Type is not ITupleType && !Lengths.IsSized(spread.Operand.Type),
            ArrayCreationExpression creation => DefaultLeaves(flowGraphs, creation.ElementType),
            StackallocExpression creation => DefaultLeaves(flowGraphs, creation.ElementType),
            DefaultExpression defaulted => DefaultLeaves(flowGraphs, defaulted.Type),
            NewExpression { Constructor: null } creation => DefaultLeaves(flowGraphs, creation.Type),
            Expression expression => LocalLifetimes.MayThrow(flowGraphs, expression),
            _ => false,
        };
    }

    private static bool DefaultLeaves(FlowGraphs flowGraphs, IMistType type)
    {
        return type switch
        {
            EnumType or ConcreteType { IsIntrinsic: true } => false,
            RefinedType refined => DefaultLeaves(flowGraphs, refined.BaseType),
            ITupleType tuple => tuple.ElementTypes.Any(type => DefaultLeaves(flowGraphs, type)),
            _ when OptionalUnion.ContainsVoid(type) => false,
            _ => Defaultability.DeclarationOf(type) is not { } declared || !Defaultability.IsDefaultable(declared)
                || StorageLeaves(flowGraphs, declared, TypeSubstitution.ForReceiver(type as ConstructedType)),
        };
    }

    private static bool StorageLeaves(FlowGraphs flowGraphs, ConcreteType declared, TypeSubstitution closing)
    {
        return (declared.BaseType is { } parent && (Defaultability.DeclarationOf(parent) is null || DefaultLeaves(flowGraphs, closing.Apply(parent, interner: null))))
            || InstanceStorage.Of(declared).Any(slot => Defaultability.StartsFromZero(declared, slot) ? DefaultLeaves(flowGraphs, closing.Apply(slot.Type, interner: null))
                : Defaultability.BlockEntry(declared, slot) is { } entry ? EntryLeaves(flowGraphs, entry, closing) : ValueLeaves(flowGraphs, slot.Initializer!));
    }

    private static bool EntryLeaves(FlowGraphs flowGraphs, DefaultEntry entry, TypeSubstitution closing)
    {
        return entry switch
        {
            DefaultValueEntry value => ValueLeaves(flowGraphs, value.Value),
            DefaultBindingEntry { BoundType: { } bound } binding => DefaultLeaves(flowGraphs, closing.Apply(bound, interner: null))
                || binding.NestedEntries.Any(nested => EntryLeaves(flowGraphs, nested, closing)),
            _ => true,
        };
    }

    private static bool ValueLeaves(FlowGraphs flowGraphs, Expression value)
    {
        return PurityJudge.ScopeNodes(value).Any(node => node is NewExpression or DefaultExpression or ArrayCreationExpression or StackallocExpression)
            || CanLeave(flowGraphs, value, new ProvenOffsets(value));
    }
}