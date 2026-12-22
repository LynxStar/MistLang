using System.Collections.Immutable;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Ownership;

internal static partial class UsesTable
{
    private static ImmutableArray<Call> Relocating(InvocationExpression node, BodyView view)
    {
        if(node.Arguments is not [var argument] || Indexability.ArrayElement(node.Type) is not { } element
            || !OptionalUnion.IsOptional(element) || Indexability.ArrayElement(Operands.Unwrapped(argument).Type) is not { } original
            || !TypeIdentity.Same(element, original))
        {
            return [RetainedRefusal(node, "growth requires the same optional element type and qualification to leave new slots empty")];
        }

        var source = Operands.Unwrapped(argument);
        Expression result = node;
        while(view.Taker(result) is ImplicitConversionExpression { Operator: null } conversion)
        {
            result = conversion;
        }

        var taker = view.Taker(result);
        if(StoragePlace(source, view) is { } place)
        {
            var field = BodyView.IsReceiver(place.Root) && place.Path is [Field { Modifiers.IsReadonly: false }];
            if(field && taker is AssignmentExpression { IsCoalescing: false } assignment && ReferenceEquals(result, assignment.Value)
                && !ResultIsUsed(assignment, view) && StoragePlace(assignment.Target, view) == place)
            {
                return [new Call { Uses = Takes.Location(Operand(source, view), UseAction.Borrow, source, view) }];
            }

            if((field || IsLeaseName(place, view)) && taker is LocalDeclarationStatement { Local: var binding }
                && view.TierOf(binding) == Holder.Borrowed && view.IsOwnedValue(source.Type))
            {
                return [new Call
                {
                    Uses = [new Use(place, view.HolderOf(place), UseAction.Borrow, node)],
                    ForwardLoan = (place, new Place(binding), node),
                    RequiresRestore = true,
                }];
            }
        }

        return [RetainedRefusal(node, "the grown array must return to its original receiver field")];
    }

    private static bool RetainedField(Expression target)
    {
        return target is FieldReferenceExpression or MemberAccessExpression { Member: FieldResult }
            && BorrowedElements.In(target.Type);
    }
}