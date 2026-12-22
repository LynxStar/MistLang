using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal readonly record struct EnumValueRead(MemberAccessExpression Access, EnumMember Member, EnumType Declaring, bool IsCertain);

/// <summary>
/// The enum members an enum member's value reads for their value, not for the variant itself. A read is
/// certain when evaluating the value always evaluates it.
/// </summary>
internal static class EnumValueReads
{
    public static IReadOnlyList<EnumValueRead> Of(EnumMember member, EnumType type)
    {
        var reads = new List<EnumValueRead>();
        var interner = new TypeInterner();

        if(member.Value is { } value)
        {
            visit(value, type.UnderlyingType, !BodyWalker.DescendantsAndSelf(value).Any(node => node is MemberAccessExpression { IsConditional: true }));
        }

        return reads;

        void visit(object node, IMistType? target, bool isCertain)
        {
            switch(node)
            {
                case LambdaExpression:
                    break;

                case MemberAccessExpression { Member: EnumMemberResult { DeclaringType: EnumType declaring, Member: var named } } access:
                    if(HoldsNoVariant(target))
                    {
                        reads.Add(new EnumValueRead(access, named, declaring, isCertain));
                    }

                    break;

                default:
                    var targets = Targets(node, target, interner);

                    foreach(var child in BodyWalker.ChildrenOf(node))
                    {
                        visit(child, targets.GetValueOrDefault(child), isCertain && IsAlwaysEvaluated(node, child));
                    }

                    break;
            }
        }
    }

    private static Dictionary<object, IMistType> Targets(object node, IMistType? target, TypeInterner interner)
    {
        IEnumerable<(object Value, IMistType To)> targets = node switch
        {
            CastExpression cast => [(cast.Operand, cast.ParameterType ?? cast.TargetType)],
            ImplicitConversionExpression { ParameterType: { } parameter } conversion => [(conversion.Operand, parameter)],
            UnaryExpression { ParameterTypes: [var parameter] } unary => [(unary.Operand, parameter)],
            BinaryExpression { ParameterTypes: [var left, var right] } binary => [(binary.Left, left), (binary.Right, right)],
            BinaryExpression { Operator: null, OperatorKind: BinaryOperatorKind.LessThan or BinaryOperatorKind.LessThanOrEqual or BinaryOperatorKind.GreaterThan or BinaryOperatorKind.GreaterThanOrEqual } order
                when OperatorAdmissibility.Underlying(order.Left.Type) is EnumType { UnderlyingType: { } ordered } => [(order.Left, ordered), (order.Right, ordered)],
            TupleLiteralExpression { ContextualSlots: { } slots } tuple => tuple.Elements.Zip(slots, (element, slot) => ((object)element, slot)),
            ObjectInitializerAssignment { TargetType: { } assigned } entry => [(entry.Value, assigned)],
            ObjectInitializerAssignment { AddParameterTypes: [var element] } entry => [(entry.Value, element)],
            SwitchExpression choice => choice.Arms.Select(arm => ((object)arm, choice.Type)),
            SwitchArm arm => target is null ? [] : [(arm.Result, target)],
            _ => ValueTargets.Of(node, interner).Where(pair => pair is { Value: not null, RequiresIdentity: false }).Select(pair => ((object)pair.Value!, pair.To)),
        };

        var found = new Dictionary<object, IMistType>(ReferenceEqualityComparer.Instance);

        foreach(var (value, to) in targets)
        {
            found[value] = to;
        }

        return found;
    }

    private static bool IsAlwaysEvaluated(object node, object child)
    {
        return node switch
        {
            CoalesceExpression fallback => ReferenceEquals(child, fallback.Left),
            BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr } test => ReferenceEquals(child, test.Left),
            SwitchExpression choice => ReferenceEquals(child, choice.Scrutinee),
            _ => true,
        };
    }

    private static bool HoldsNoVariant(IMistType? target)
    {
        return target is not null && Requirement.Unrefined(target) is var own
            && (OptionalUnion.InnerType(own) is { } inner ? HoldsNoVariant(inner) : own is ConcreteType { FullyQualifiedName: not "System.Object" });
    }
}