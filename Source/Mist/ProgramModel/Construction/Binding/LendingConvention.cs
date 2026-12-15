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
/// A borrowed owned struct denotes the lender's storage (Requirement 7.1). A readonly struct can keep
/// its value representation. A synchronous borrowed type parameter always takes a reference.
/// </summary>
internal static class LendingConvention
{
    public static bool ByLocation(Parameter parameter)
    {
        return ByLocation(parameter, asynchronous: false);
    }

    public static bool ByLocation(Parameter parameter, bool asynchronous)
    {
        return BorrowsTypeParameter(parameter)
            ? !asynchronous || !AllowsCopy(parameter.Type)
            : Borrows(parameter) && Located(parameter.Type);
    }

    private static bool Borrows(Parameter parameter)
    {
        return parameter.Modifier is { IsRef: false, Ownership: OwnershipKind.Borrowed };
    }

    public static bool BorrowsTypeParameter(Parameter parameter)
    {
        return Borrows(parameter) && Requirement.Unrefined(parameter.Type) is TypeParameter;
    }

    public static bool LendsStorage(Parameter parameter, IMistType argument)
    {
        return BorrowsTypeParameter(parameter) ? LendsStorage(argument) : ByLocation(parameter);
    }

    public static bool LendsStorage(IMistType argument)
    {
        return Requirement.Unrefined(argument) is TypeParameter || Located(argument);
    }

    public static bool PassesLocation(Parameter parameter, Method? asyncMember = null)
    {
        if(asyncMember is Operator or CastOperator or Constructor { ChainKind: not ConstructorChainKind.None }
            && AllowsPrivateCopy(parameter))
        {
            return false;
        }

        return parameter.Modifier.IsRef || parameter.Modifier.Direction is not ByRefDirection.None || ByLocation(parameter, asyncMember is not null);
    }

    public static bool Located(IMistType type)
    {
        return Requirement.Unrefined(type) switch
        {
            UnionType union => union.Constituents.Any(LocatedMember),
            ITupleType tuple => tuple.ElementTypes.Any(LocatedMember),
            var plain => LocatedStruct(plain),
        };
    }

    public static bool LocatedStruct(IMistType type)
    {
        return Requirement.Unrefined(type) switch
        {
            TypeParameter parameter => OwnedTypes.ConstrainedOwned(parameter),
            StructType structure => MutableOwner(structure),
            ConstructedType { Definition: StructType structure } => MutableOwner(structure),
            _ => false,
        };
    }

    public static bool LocatedMember(IMistType member)
    {
        return Requirement.Unrefined(member) is not TypeParameter && Located(member);
    }

    private static bool MutableOwner(StructType structure)
    {
        return OwnedDeclarations.IsOwned(structure) && (!structure.IsReadonly || !AllowsCopy(structure));
    }

    public static bool AllowsCopy(IMistType type)
    {
        return OwnedTypes.DisciplineOf(type) is not (SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine);
    }

    public static bool AllowsPrivateCopy(Parameter parameter)
    {
        return ByLocation(parameter) && AllowsCopy(parameter.Type);
    }

    public static bool AllowsPrivateCopy(Parameter parameter, IMistType argument)
    {
        return AllowsPrivateCopy(parameter) && AllowsCopy(argument);
    }

    public static bool RequiresOriginal(Parameter parameter)
    {
        return PassesLocation(parameter) && !AllowsPrivateCopy(parameter);
    }

    public static bool LendsCopy(Parameter parameter, IMistType argument)
    {
        return Borrows(parameter) && !ByLocation(parameter)
            && Requirement.Unrefined(argument) is TypeParameter open && open.ConstraintsList.OfType<KeywordConstraint>().Any(constraint => constraint.Kind == TypeParameterConstraintKind.Owned);
    }

    public static bool ClonesStructCopy(Parameter parameter, IMistType type, CloneDerivation clones)
    {
        return Borrows(parameter) && OwnedTypes.IsValue(Requirement.Unrefined(parameter.Type))
            && OwnedTypes.IsValue(Requirement.Unrefined(type))
            && OwnedTypes.IsOwnedType(type, clones) && OwnedStructCopies.Of(type, clones).Required
            && CallableClone(type, clones, new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance));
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
}