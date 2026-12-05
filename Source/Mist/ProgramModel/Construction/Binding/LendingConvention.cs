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
            var unrefined => OwnedTypes.IsValue(unrefined) && Substructural(ResultTransfers.Discipline(unrefined)),
        };
    }

    public static bool LendsCopy(Parameter parameter, IMistType argument)
    {
        return parameter.Modifier is { IsRef: false, Ownership: OwnershipKind.Borrowed } && !ByLocation(parameter)
            && Requirement.Unrefined(argument) is TypeParameter open && open.ConstraintsList.OfType<KeywordConstraint>().Any(constraint => constraint.Kind == TypeParameterConstraintKind.Owned);
    }

    // Only an independently held copy can be released at the callee's scope exit.
    public static bool BorrowsStructCopy(Parameter parameter, IMistType type, CloneDerivation clones)
    {
        return parameter.Modifier is { IsRef: false, Ownership: OwnershipKind.Borrowed }
            && OwnedTypes.IsValue(Requirement.Unrefined(parameter.Type))
            && !ByLocation(parameter) && OwnedTypes.IsValue(Requirement.Unrefined(type)) && !Located(type)
            && OwnedTypes.IsOwnedType(type, clones) && CanEndCopy(type)
            && (!OwnedStructCopies.Of(type, clones).Required || CallableClone(type, clones, new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance)));
    }

    public static bool ClonesStructCopy(Parameter parameter, IMistType type, CloneDerivation clones)
    {
        return BorrowsStructCopy(parameter, type, clones) && Of(type, clones) == LendForm.Clone;
    }

    public static LendForm Of(IMistType closed, CloneDerivation clones)
    {
        var type = Requirement.Unrefined(closed);
        if(Located(type))
        {
            return LendForm.Location;
        }

        if(!OwnedTypes.IsValueHolder(type))
        {
            return type is TypeParameter ? LendForm.Copy : LendForm.Reference;
        }

        return OwnedStructCopies.Of(type, clones).Required ? LendForm.Clone : LendForm.Copy;
    }

    public static bool IndirectCopyDrop(IMistType type)
    {
        return StructDefinition(type) is { IsRef: false } structure
            && DirectDrop(structure) is { Modifiers.Accessibility: Accessibility.Private or Accessibility.Protected } drop
            && OptionalUnion.IsVoid(drop.ReturnType);
    }

    private static bool CanEndCopy(IMistType type)
    {
        var structure = StructDefinition(type);
        if(structure is null || DirectDrop(structure) is not { } drop)
        {
            return true;
        }

        return drop.Modifiers is { IsStatic: false, IsAsync: false, IsRef: false }
            && drop.TypeParametersList.Count == 0 && drop.ContextBindingsList.Count == 0
            && (drop.Modifiers.Accessibility is Accessibility.Public or Accessibility.Internal || IndirectCopyDrop(type));
    }

    private static StructType? StructDefinition(IMistType type)
    {
        var unrefined = Requirement.Unrefined(type);
        return ((unrefined as ConstructedType)?.Definition ?? unrefined) as StructType;
    }

    private static Method? DirectDrop(StructType type)
    {
        return type.MethodsList.Find(method => method is { Name: "Drop", ParametersList.Count: 0 });
    }

    private static bool CallableClone(IMistType type, CloneDerivation clones, HashSet<ConcreteType> visiting)
    {
        return CloneDerivation.Copied(type).All(leaf => CallableLeaf(leaf, clones, visiting));
    }

    private static bool CallableLeaf(IMistType type, CloneDerivation clones, HashSet<ConcreteType> visiting)
    {
        var verdict = clones.Judge(type);
        if(verdict.Kind == CloneKind.Unchangeable)
        {
            return true;
        }

        if(!verdict.IsClonable)
        {
            return false;
        }

        var definition = (type as ConstructedType)?.Definition ?? type;
        if(definition is not ConcreteType concrete)
        {
            return true;
        }

        var substitution = TypeSubstitution.ForReceiver(type as ConstructedType);
        if(verdict.Kind == CloneKind.Declared)
        {
            return concrete.MethodsList.Any(method => CloneCalls.IsClone(method)
                && method.Modifiers is { Accessibility: Accessibility.Public or Accessibility.Internal, IsAsync: false, IsRef: false }
                && method.TypeParametersList.Count == 0 && method.ContextBindingsList.Count == 0
                && Requirement.Unrefined(substitution.Apply(method.ReturnType, interner: null)).FullyQualifiedName == type.FullyQualifiedName);
        }

        if(!visiting.Add(concrete))
        {
            return true;
        }

        try
        {
            return InstanceStorage.Of(concrete).All(slot => CallableClone(substitution.Apply(slot.Type, interner: null), clones, visiting))
                && (concrete.BaseType is null || CallableClone(substitution.Apply(concrete.BaseType, interner: null), clones, visiting));
        }
        finally
        {
            _ = visiting.Remove(concrete);
        }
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