using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// The type parameter declared <c>readonly</c> whose value a receiver is. A generic body cannot change such a value
/// (readonly-contexts Requirement 12.3). Unlike a readonly parameter's, the promise is the type's and stops at the
/// value itself: what a field of it refers to has a type of its own, as it does on any closed readonly type. A struct
/// or tuple stored in a field is part of the value.
/// </summary>
internal static partial class ReadonlyConstrainedReceivers
{
    public static TypeParameter? ParameterOf(FlowGraphs flowGraphs, Expression? receiver)
    {
        if(receiver is null)
        {
            return null;
        }

        return Constrained(receiver.Type) ?? Operands.Selected(receiver).Select(selected => OfSelected(flowGraphs, selected)).FirstOrDefault(parameter => parameter is not null);
    }

    public static TypeParameter? Constrained(IMistType type)
    {
        var unrefined = Requirement.Unrefined(type);
        var present = OptionalUnion.InnerType(unrefined) is { } inner ? Requirement.Unrefined(inner) : unrefined;

        return present is TypeParameter parameter and not TypeSlot
            && ConstraintEntailment.GuaranteesKeyword(parameter, TypeParameterConstraintKind.Readonly)
            ? parameter
            : null;
    }

    public static TypeParameter? LentBy(FlowGraphs flowGraphs, Expression access)
    {
        return ReadonlyReceiverPath.IsReference(access)
            ? new ValueNames(flowGraphs, new ValueBody(access, ValueBody.Constrained, false)).ReturnedBy(access) as TypeParameter
            : null;
    }

    public static string Describe(TypeParameter parameter)
    {
        return $"a value of readonly type parameter '{parameter.Name}'";
    }

    private static TypeParameter? OfSelected(FlowGraphs flowGraphs, Expression selected)
    {
        return Constrained(selected.Type) ?? (!OwnedTypes.IsValueHolder(selected.Type) ? null
            : selected is MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var holder } ? ParameterOf(flowGraphs, holder)
            : LentBy(flowGraphs, selected));
    }
}