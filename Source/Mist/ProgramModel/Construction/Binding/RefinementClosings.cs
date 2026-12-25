using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// A type whose dependent slot is written with a refinement of the slot's domain names no single value of the
/// slot, so nothing creates, defaults or stamps it, and no storage of one value is reached through it
/// (runtime-dependent-values Requirements 5.3 and 10.4).
/// </summary>
internal static class RefinementClosings
{
    public static RefinementArgument? Argument(
        IMistType written, TypeParameter slot, TypeInterner interner, Action<TypeParameter>? completeDomain = null, bool domainsPending = false)
    {
        if(slot is not { IsDependent: true, IsPack: false, DeclaringMethod: null } || Requirement.Refined(written) is null)
        {
            return null;
        }

        if(slot.Domain is null)
        {
            completeDomain?.Invoke(slot);
        }

        if(slot.Domain is not { } domain)
        {
            return null;
        }

        // The domain resolver validates struct storage after all member signatures are available.
        var samePendingStruct = domainsPending && Requirement.Unrefined(domain) is StructType structure
            && ReferenceEquals(Requirement.Unrefined(written), structure);
        if(!samePendingStruct && !DependentDomains.Forwards(written, domain))
        {
            return null;
        }

        return interner.GetOrCreateRefinement(ConversionRelation.Unrefined(domain), written, contract: null, slot: slot);
    }

    public static bool LiesInDomain(RefinementArgument argument, IMistType domain)
    {
        if(DependentDomains.Primitive(domain) is { } primitive && DependentDomains.KindOf(primitive) == DependentKind.ReadonlyStampable)
        {
            return StampedTypeFits(argument.Refinement, domain);
        }

        return Requirement.Refined(argument.Refinement) is null
            || (Requirement.ValuesOf(argument.Refinement) is { } values && values.IsSubsetOf(Requirement.ValuesOf(domain) ?? Admitted.Everything));
    }

    public static bool StampedTypeFits(IMistType source, IMistType target)
    {
        return DependentDomains.Forwards(source, target)
            && (Requirement.Refined(target) is not RefinedType refinement || ContractImplication.IncludesRefinement(source, refinement));
    }

    public static (TypeParameter Parameter, RefinementArgument Argument)? Slot(IMistType? type)
    {
        return FindSlot(type, (_, argument) => argument is RefinementArgument) is (var parameter, RefinementArgument argument)
            ? (parameter, argument)
            : null;
    }

    public static TypeParameter? UnspecifiedSlot(IMistType type)
    {
        return FindSlot(type, (_, argument) => argument is UnknownType or UnknownValueType)?.Parameter;
    }

    public static bool StorageNeedsValue(IMistType type)
    {
        return Ancestry.Unwrap(type) switch
        {
            ITupleType tuple => tuple.ElementTypes.Any(StorageNeedsValue),
            ConstructedType { Definition: ConcreteType { IsIntrinsic: false } } closing => Slot(closing) is not null,
            _ => false,
        };
    }

    private static (TypeParameter Parameter, IMistType Argument)? FindSlot(IMistType? type, Func<IMistType, IMistType, bool> matches)
    {
        for(var current = type is null ? null : Ancestry.Unwrap(type) as ConstructedType; current is not null; current = current.Enclosing)
        {
            if(current.Definition is not IHasTypeParameters definition)
            {
                continue;
            }

            foreach(var parameter in definition.TypeParametersList)
            {
                if(parameter is { IsDependent: true, IsPack: false } && parameter.Ordinal < current.TypeArguments.Count
                    && current.TypeArguments[parameter.Ordinal] is { } argument && matches(current.Definition, argument))
                {
                    return (parameter, argument);
                }
            }
        }

        return null;
    }

    public static TypeParameter? NoValue(IMistType type, LookupResult? member = null)
    {
        if(member is not null && SlotRead(member) is { } slot)
        {
            return TypeSubstitution.ForMember(Ancestry.Unwrap(type) as ConstructedType, member, interner: null).Apply(slot, interner: null)
                is RefinementArgument or UnknownType or UnknownValueType ? slot : null;
        }

        if(member is null)
        {
            return Slot(type)?.Parameter;
        }

        return HoldsStorage(member) ? Slot(type)?.Parameter ?? UnknownStorage(type, member) : null;
    }

    private static TypeParameter? UnknownStorage(IMistType type, LookupResult member)
    {
        var substitution = TypeSubstitution.ForMember(Ancestry.Unwrap(type) as ConstructedType, member, interner: null);
        var declaring = member switch
        {
            FieldResult field => field.DeclaringType,
            PropertyResult property => property.DeclaringType,
            _ => null,
        };

        return UnknownSlots(declaring as MemberType, substitution).FirstOrDefault();
    }

    private static IEnumerable<TypeParameter> UnknownSlots(MemberType? declaring, TypeSubstitution substitution)
    {
        for(var owner = declaring; owner is not null; owner = owner.DeclaringType as MemberType)
        {
            foreach(var parameter in owner.TypeParametersList)
            {
                if(parameter is { IsDependent: true, IsPack: false }
                    && substitution.Apply(parameter, interner: null) is UnknownType or (UnknownValueType and not RefinementArgument))
                {
                    yield return parameter;
                }
            }
        }
    }

    private static TypeParameter? SlotRead(LookupResult member)
    {
        return member is PropertyResult { Property.ProjectedParameter: { } projected } ? projected : InstanceSlotRead.Parameter(member);
    }

    public static bool Refuse(IMistType type, LookupResult? member, Storm.Runtime.SyntaxNode node, DiagnosticBag diagnostics)
    {
        return ReportRefusal(type, member, NoValue(type, member), node, diagnostics);
    }

    public static bool RefuseCreation(IMistType type, Storm.Runtime.SyntaxNode node, DiagnosticBag diagnostics)
    {
        return ReportRefusal(type, null, NoCreationValue(type), node, diagnostics);
    }

    public static TypeParameter? NoCreationValue(IMistType type)
    {
        return FindSlot(type, (definition, argument) => argument is RefinementArgument
            || (argument is UnknownType or UnknownValueType && !RunTimeClosings.IsSpan(definition)))?.Parameter;
    }

    private static bool ReportRefusal(IMistType type, LookupResult? member, TypeParameter? parameter, Storm.Runtime.SyntaxNode node, DiagnosticBag diagnostics)
    {
        if(parameter is null)
        {
            return false;
        }

        var name = member switch
        {
            FieldResult field => field.Field.Name,
            PropertyResult { Property: { ProjectedParameter: null } property } => property.Name,
            _ => null,
        };

        diagnostics.ReportAtNodeTyped(
            ProgramModelDiagnostics.ClosingHasNoValue, node, null,
            DiagnosticSnapshot.Type(type), new NameValue(parameter.Name), new OptionalValue(SlotKind.Name, name is null ? null : new NameValue($" '{name}'")));
        return true;
    }

    public static bool HoldsStorage(LookupResult found)
    {
        return found switch
        {
            FieldResult { Field.Modifiers.IsStatic: true } => true,
            PropertyResult { Property: { Modifiers.IsStatic: true, HasBackingStorage: true } } => true,
            _ => false,
        };
    }
}