using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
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
/// <c>affine</c> constraint takes every closing by location, and one under <c>owned</c> takes each closing in its own form, so
/// the backend lends it through a copy made for the closing (<see cref="LendsCopy"/>).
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

    public static bool ClonesOperand(Parameter parameter, Expression operand, CloneDerivation clones)
    {
        return parameter.Modifier is { IsRef: false, Ownership: OwnershipKind.Borrowed } && !ByLocation(parameter) && Of(operand.Type, clones) == LendForm.Clone
            && !FreshLeaves.All(operand);
    }

    public static bool LendsCopy(Parameter parameter, IMistType argument)
    {
        return parameter.Modifier is { IsRef: false, Ownership: OwnershipKind.Borrowed } && !ByLocation(parameter)
            && Requirement.Unrefined(argument) is TypeParameter open && open.ConstraintsList.OfType<KeywordConstraint>().Any(constraint => constraint.Kind == TypeParameterConstraintKind.Owned);
    }

    public static LendForm Of(IMistType closed, CloneDerivation clones)
    {
        var type = Requirement.Unrefined(closed);
        if(Located(type))
        {
            return LendForm.Location;
        }

        if(!ThisTiers.IsValueHolder(type))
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