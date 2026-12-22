using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The reads of other enums' members that an enum's own values must hold written out. The target runs a
/// type's initializer whole, so when two enums read each other no order of their fields sets each one in
/// time. A read stays a read where its enum does not lead back here, where the value would be computed or
/// an effect moved by writing it out, and where the variant itself is kept rather than its value.
/// </summary>
internal static class EnumMemberInlining
{
    public static IReadOnlySet<MemberAccessExpression> Of(EnumType type)
    {
        var inlined = new HashSet<MemberAccessExpression>(ReferenceEqualityComparer.Instance);

        foreach(var member in type.MembersList.Where(member => member.Value is not null))
        {
            visit(member.Value!, type.UnderlyingType);
        }

        return inlined;

        void visit(object node, IMistType? target)
        {
            switch(node)
            {
                case LambdaExpression:
                    break;

                case MemberAccessExpression { Member: EnumMemberResult { DeclaringType: EnumType declaring, Member.Value: { } value } } read:
                    if(HoldsNoVariant(target) && LeadsBack(declaring, type) && inlined.Add(read))
                    {
                        visit(value, declaring.UnderlyingType);
                    }

                    break;

                case CastExpression { Operator: null } cast:
                    visit(cast.Operand, cast.TargetType);
                    break;

                default:
                    foreach(var child in BodyWalker.ChildrenOf(node))
                    {
                        visit(child, null);
                    }

                    break;
            }
        }
    }

    private static bool HoldsNoVariant(IMistType? target)
    {
        return target is not null && Requirement.Unrefined(target) is ConcreteType { FullyQualifiedName: not "System.Object" };
    }

    private static bool LeadsBack(EnumType from, EnumType type)
    {
        if(ReferenceEquals(from, type))
        {
            return false;
        }

        var reached = new HashSet<EnumType> { from };
        var pending = new Stack<EnumType>(reached);
        var returns = false;

        while(pending.TryPop(out var current))
        {
            if(!current.MembersList.TrueForAll(member => IsRepeatable(member.Value)))
            {
                return false;
            }

            foreach(var named in current.MembersList.SelectMany(EnumMemberOrder.Reads).Select(read => ((EnumMemberResult)read.Member!).DeclaringType).OfType<EnumType>())
            {
                if(ReferenceEquals(named, type))
                {
                    returns = true;
                }
                else if(reached.Add(named))
                {
                    pending.Push(named);
                }
            }
        }

        return returns;
    }

    private static bool IsRepeatable(Expression? value)
    {
        return value switch
        {
            null or LiteralExpression => true,
            MemberAccessExpression { IsConditional: false, Member: EnumMemberResult } => true,
            CastExpression { Operator: null, LookupParameterType: null } cast => IsRepeatable(cast.Operand),
            UnaryExpression { Operator: null or { Modifiers.IsIntrinsic: true } } unary => IsRepeatable(unary.Operand),
            BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr } => false,
            BinaryExpression { Operator: null or { Modifiers.IsIntrinsic: true } } binary => IsRepeatable(binary.Left) && IsRepeatable(binary.Right),
            _ => false,
        };
    }
}