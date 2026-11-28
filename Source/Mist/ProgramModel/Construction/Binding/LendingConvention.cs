using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal enum LendForm
{
    Reference,
    Copy,
    Clone,
    Location,
}

/// <summary>
/// How an object borrow lends its argument (ownership-v3 Requirement 7.1): a class by its reference, a struct by a copy that
/// clones its owned slots, and a <c>linear</c> or <c>affine</c> struct by its storage location, which a copy would turn into a
/// second holder. The convention is the declared parameter's, so a generic <c>borrowed T</c> under a <c>linear</c> or
/// <c>affine</c> constraint takes every closing by location. An optional or union holding such a struct would be copied as well,
/// and the C# backend cannot lend the member it holds by location (<see cref="HoldsLocated"/>).
/// </summary>
internal static class LendingConvention
{
    public static bool ByLocation(Parameter parameter)
    {
        return parameter.Modifier is { IsRef: false, Ownership: OwnershipKind.Borrowed } && Located(parameter.Type);
    }

    public static bool PassesLocation(Parameter parameter)
    {
        return parameter.Modifier.IsRef || parameter.Modifier.Direction is not ByRefDirection.None || ByLocation(parameter);
    }

    public static bool Located(IMistType type)
    {
        return Requirement.Unrefined(type) switch
        {
            TypeParameter parameter => Constrained(parameter),
            var unrefined => ThisTiers.IsValue(unrefined) && Substructural(ResultTransfers.Discipline(unrefined)),
        };
    }

    public static bool HoldsLocated(IMistType type)
    {
        return UnionMembers.Of(type) is { } members && members.Any(member => ThisTiers.IsValue(Requirement.Unrefined(member)) && Located(member));
    }

    public static LendForm Of(IMistType closed, CloneDerivation clones)
    {
        var type = Requirement.Unrefined(closed);
        if(Located(type))
        {
            return LendForm.Location;
        }

        if(!ThisTiers.IsValue(type))
        {
            return type is TypeParameter ? LendForm.Copy : LendForm.Reference;
        }

        return OwnedStructCopies.Of(type, clones).Required ? LendForm.Clone : LendForm.Copy;
    }

    private static bool Constrained(TypeParameter parameter)
    {
        return parameter.ConstraintsList.OfType<KeywordConstraint>()
            .Any(constraint => constraint.Kind is TypeParameterConstraintKind.Linear or TypeParameterConstraintKind.Affine);
    }

    private static bool Substructural(SubstructuralDiscipline discipline)
    {
        return discipline is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine;
    }
}