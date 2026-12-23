using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// Whether evaluating an operand can leave its statement, by a throw or a propagated failure. A kind that only
/// combines its parts is answered by them, since the walk visits each part too. An array index and an array size
/// are parts of that kind: their bounds are proven before the program runs.
/// </summary>
internal static class StatementExits
{
    public static bool CanLeave(Expression operand)
    {
        return PurityJudge.ScopeNodes(operand).Any(Leaves);
    }

    public static bool Propagates(ObjectInitializerAssignment entry)
    {
        return PurityJudge.ScopeNodes(entry).Any(node => node is ResultPropagationExpression);
    }

    private static bool Leaves(object node)
    {
        return node switch
        {
            BinaryExpression { Operator: null or { Modifiers.IsIntrinsic: true } } or UnaryExpression { Operator: null or { Modifiers.IsIntrinsic: true } }
                or CompoundAssignmentExpression { Operator: null or { Modifiers.IsIntrinsic: true } } => false,
            ImplicitConversionExpression { Operator: null or { Modifiers.IsIntrinsic: true } } or CastExpression { Operator: null or { Modifiers.IsIntrinsic: true } } => false,
            FieldReferenceExpression or MemberAccessExpression { Member: FieldResult or EnumMemberResult } => false,
            CoalesceExpression or SwitchExpression or IsPatternExpression or AnonymousObjectExpression or ArrayLiteralExpression or RangeExpression
                or FlagsLiteralExpression or FlagReadExpression or FlagChangeExpression or RegexLiteralExpression or FunctionReferenceExpression
                or AsyncBlockExpression or AsyncExpression { IsLift: true } => false,
            AsExpression { Refinement: var refinement } => refinement is not null && PurityJudge.ScopeNodes(refinement).Any(Leaves),
            TypeTestPattern { Refinement: { } refinement } => PurityJudge.ScopeNodes(refinement).Any(Leaves),
            PropertySubpattern subpattern => PatternCalls.GetterOf(subpattern) is not null,
            ListPattern list => PatternCalls.Of(list).Any(),
            InterpolatedStringExpression text => text.Parts.Any(part => part is InterpolatedStringHole),
            AssignmentExpression assignment => LocalLifetimes.IsTracked(assignment.Target.Type),
            IndexExpression index => !Lengths.IsSized(index.Receiver.Type),
            SpreadExpression spread => spread.Operand.Type is not ITupleType && !Lengths.IsSized(spread.Operand.Type),
            ArrayCreationExpression creation => DefaultLeaves(creation.ElementType),
            StackallocExpression creation => DefaultLeaves(creation.ElementType),
            DefaultExpression defaulted => DefaultLeaves(defaulted.Type),
            NewExpression { Constructor: null } creation => DefaultLeaves(creation.Type),
            Expression expression => LocalLifetimes.MayThrow(expression),
            _ => false,
        };
    }

    private static bool DefaultLeaves(IMistType type)
    {
        return type switch
        {
            EnumType or ConcreteType { IsIntrinsic: true } => false,
            ITupleType tuple => tuple.ElementTypes.Any(DefaultLeaves),
            _ when OptionalUnion.IsOptional(type) => false,
            _ => Defaultability.DeclarationOf(type) is not StructType { BaseType: null } declared || !Defaultability.IsDefaultable(declared)
                || InstanceStorage.Of(declared).Any(slot => !Defaultability.StartsFromZero(declared, slot) || DefaultLeaves(slot.Type)),
        };
    }
}