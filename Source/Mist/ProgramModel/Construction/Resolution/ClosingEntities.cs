using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed class ClosingEntities(TypeInterner? interner) : IClosingReading, IClosingRecords
{
    public static readonly ClosingEntities Uninterned = new(null);

    public ISlotEntities Slots => SlotEntities.Uninterned;

    public bool IsError(IMistType subject)
    {
        return subject is ErrorType;
    }

    public IReadOnlyList<ITypeParameter>? ParametersOf(IMistType definition)
    {
        return (definition as IHasTypeParameters)?.TypeParametersList;
    }

    public IClosingSubstitution ForReceiver(IConstructedType? receiver)
    {
        return TypeSubstitution.ForReceiver((ConstructedType?)receiver);
    }

    public IClosingSubstitution ForParameters(IReadOnlyList<ITypeParameter> parameters, IReadOnlyList<IMistType> arguments)
    {
        return TypeSubstitution.ForParameters((IReadOnlyList<TypeParameter>)parameters, arguments);
    }

    public IClosingSubstitution Forwarding(IReadOnlyList<ITypeParameter> parameters)
    {
        return ForParameters(parameters, parameters);
    }

    public IClosingSubstitution Extend(IClosingSubstitution closing, IClosingSubstitution inner)
    {
        return ((TypeSubstitution)closing).Extend((TypeSubstitution)inner);
    }

    public IEnumerable<IMistType> ArgumentsOf(IClosingSubstitution closing)
    {
        return ((TypeSubstitution)closing).Bindings.Values;
    }

    public IMistType Apply(IClosingSubstitution closing, IMistType written)
    {
        return ((TypeSubstitution)closing).Apply(written, interner);
    }

    public IMistType Applied(IMistType written, IMistType closing, IMistType conformer)
    {
        return TypeSlots.Applied(written, closing, conformer);
    }

    public IMistType Construct(IMistType definition, IReadOnlyList<IMistType> arguments, IConstructedType? enclosing)
    {
        return interner?.GetOrCreateConstructedType(definition, arguments, (ConstructedType?)enclosing)
            ?? new ConstructedType(definition, arguments, (ConstructedType?)enclosing);
    }

    public TypeApplication Projected(IMistType definition, IReadOnlyList<IMistType> arguments)
    {
        var (projected, referents) = ClassType.Project(definition, arguments);
        return new TypeApplication(projected, referents);
    }

    public IClosingScope? OuterOf(IClosingScope scope)
    {
        return ((Scope)scope).Parent;
    }

    public IReadOnlyList<ITypeParameter> DeclaredBy(IClosingScope scope)
    {
        return scope switch
        {
            TypeScope { Type: IHasTypeParameters type } => type.TypeParametersList,
            ExtensionScope { Block: { } block } => block.TypeParametersList,
            MemberScope member => member.TypeParameters,
            _ => [],
        };
    }

    public IMistType? OwnerOf(IClosingScope scope)
    {
        return (scope as TypeScope)?.Type;
    }

    public IClosingScope? ScopeOf(IMethod method)
    {
        return ((Method)method).Scope;
    }

    public IClosingScope? StorageScopeOf(IField stored)
    {
        return ((Field)stored).Scope;
    }

    public IClosingScope? StorageScopeOf(IProperty property)
    {
        return ((Property)property).Scope;
    }

    public IClosingSubstitution BlockClosingOf(IMethod method)
    {
        return ((Method)method).BlockClosing;
    }

    public bool HasBody(IMethod method)
    {
        return ((Method)method).Body is not null;
    }

    public IMistType? DeclaringTypeOf(IMethod method)
    {
        return ((Method)method).DeclaringType;
    }

    public IMistType? ConformerOf(IMistType? source)
    {
        return TypeSubstitution.Conformer(source);
    }

    public IRecordedType Application(
        IMistType definition, IReadOnlyList<IMistType> arguments, IConstructedType? enclosing, SyntaxNode node, IClosingScope? boundIn, SiteMark mark)
    {
        return new TypeClosing(definition, arguments, (ConstructedType?)enclosing, node, (Scope?)boundIn, mark.Site, (MistType?)mark.Subject);
    }

    public IRecordedArgument Argument(
        ITypeParameter parameter, IMistType argument, SyntaxNode node, IClosingSubstitution closing, IClosingScope? boundIn, SiteMark mark,
        ISlotFilling? filling)
    {
        return new TypeArgumentClosing(
            (TypeParameter)parameter, argument, node, (TypeSubstitution)closing, (Scope?)boundIn, mark.Site, (MistType?)mark.Subject,
            (SlotFilling?)filling);
    }

    public IRecordedMember Member(
        IClosingScope owner, IClosingSubstitution closing, SyntaxNode node, IClosingScope? boundIn, bool hasAdaptedStorage)
    {
        return new MemberClosing((Scope)owner, (TypeSubstitution)closing, node, (Scope?)boundIn, hasAdaptedStorage);
    }

    public IRecordedApplication Captured(IMistType applied, bool isTarget)
    {
        return new SubstitutionTypeApplication(applied, isTarget);
    }

    public ISlotFilling Filling(IMistType closing, IMistType conformer)
    {
        return new SlotFilling(closing, conformer);
    }
}