using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static partial class OperatorBinder
{
    private static bool TestsRefinementClosing(IMistType source, IMistType target)
    {
        if(source is not ConstructedType { Definition: MemberType declaration } held
            || target is not ConstructedType tested
            || !ReferenceEquals(declaration, tested.Definition)
            || !(ReferenceEquals(held.Enclosing, tested.Enclosing)
                || (held.Enclosing is { } outer && tested.Enclosing is { } other && ConversionRelation.IsIdentity(outer, other)))
            || !held.TypeArguments.Any(argument => argument is RefinementArgument)
            || held.TypeArguments.Count != tested.TypeArguments.Count
            || held.TypeArguments.Count != declaration.TypeParametersList.Count)
        {
            return false;
        }

        foreach(var parameter in declaration.TypeParametersList)
        {
            var from = held.TypeArguments[parameter.Ordinal];
            var to = tested.TypeArguments[parameter.Ordinal];

            if(parameter is { IsDependent: true, IsPack: false })
            {
                // An abstract's object may answer another closing besides the one this value holds.
                if(declaration is not AbstractType && DisjointSlots(from, to))
                {
                    return false;
                }
            }
            else if(!ReferenceEquals(from, to) && !ConversionRelation.IsIdentity(from, to))
            {
                return false;
            }
        }

        return true;
    }

    private static bool DisjointSlots(IMistType from, IMistType to)
    {
        if(from is LiftedType left && to is LiftedType right)
        {
            return !Equals(left.Value, right.Value);
        }

        return SlotReads.Refinement(FactState.Empty, from) is { } held
            && SlotReads.Refinement(FactState.Empty, to) is { } tested
            && held.And(tested).Intervals.IsEmpty;
    }
}