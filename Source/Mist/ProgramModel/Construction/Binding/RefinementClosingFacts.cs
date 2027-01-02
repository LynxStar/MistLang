using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed class RefinementClosingFacts : IRefinementProofs, IClosingFacts
{
    public static readonly RefinementClosingFacts Instance = new();

    private static readonly AdmittedValues All = new(Admitted.Everything);

    private RefinementClosingFacts()
    {
    }

    public bool IsDependent(ITypeParameter slot)
    {
        return ((TypeParameter)slot).IsDependent;
    }

    public bool IsPack(ITypeParameter slot)
    {
        return ((TypeParameter)slot).IsPack;
    }

    public bool IsOfMethod(ITypeParameter slot)
    {
        return ((TypeParameter)slot).DeclaringMethod is not null;
    }

    public IRefinedType? RefinementOf(IMistType subject)
    {
        return (RefinedType?)Requirement.Refined(subject);
    }

    public IMistType Underlying(IMistType subject)
    {
        return Requirement.Unrefined(subject);
    }

    public bool Forwards(IMistType source, IMistType target)
    {
        return DependentDomains.Forwards(source, target);
    }

    public bool Includes(IMistType source, IRefinedType refinement)
    {
        return ContractImplication.IncludesRefinement(source, (RefinedType)refinement);
    }

    public bool IsReadonlyStampable(IMistType domain)
    {
        return DependentDomains.Primitive(domain) is { } primitive && DependentDomains.KindOf(primitive) == DependentKind.ReadonlyStampable;
    }

    public IAdmittedValues? ValuesOf(IMistType subject)
    {
        return Requirement.ValuesOf(subject) is { } values ? new AdmittedValues(values) : null;
    }

    public IAdmittedValues Everything()
    {
        return All;
    }

    public IMistType Unwrapped(IMistType subject)
    {
        return Ancestry.Unwrap(subject);
    }

    public bool IsSpan(IMistType definition)
    {
        return WellKnownTypes.IsSpan(definition);
    }

    public ITypeParameter? ProjectedSlot(IProperty property)
    {
        return ((Property)property).ProjectedParameter;
    }

    public bool HasBackingStorage(IProperty property)
    {
        return ((Property)property).HasBackingStorage;
    }

    public IMemberClosing ClosingAt(IMistType subject, LookupResult member)
    {
        return new MemberClosing(TypeSubstitution.ForMember(Ancestry.Unwrap(subject) as ConstructedType, member, interner: null));
    }

    private sealed class MemberClosing(TypeSubstitution substitution) : IMemberClosing
    {
        public IMistType ArgumentOf(ITypeParameter slot)
        {
            return substitution.Apply((TypeParameter)slot, interner: null);
        }
    }

    private sealed class AdmittedValues(Admitted values) : IAdmittedValues
    {
        private readonly Admitted values = values;

        public bool IsSubsetOf(IAdmittedValues other)
        {
            return values.IsSubsetOf(((AdmittedValues)other).values);
        }
    }
}

internal sealed class RefinementArgumentSteps(TypeInterner interner, Action<TypeParameter>? completeDomain) : IRefinementArgumentSteps
{
    public void Complete(ITypeParameter slot)
    {
        completeDomain?.Invoke((TypeParameter)slot);
    }

    public IMistType Close(IMistType written, IMistType domain, ITypeParameter slot)
    {
        return interner.GetOrCreateRefinement(ConversionRelation.Unrefined(domain), written, contract: null, slot: (TypeParameter)slot);
    }
}