using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Types;

internal sealed class NewtypeEntities(IMistType sourceType, TypeInterner interner) : INewtypeEntities
{
    private TypeSubstitution? substitution;

    public bool IsPack(ITypeParameter parameter)
    {
        return ((TypeParameter)parameter).IsPack;
    }

    public bool HasBody(IMethod method)
    {
        return ((Method)method).Body is not null;
    }

    public bool SharesDeclaration(IMethod first, IMethod second)
    {
        return ReferenceEquals(((Method)first).DeclarationNode, ((Method)second).DeclarationNode);
    }

    public bool HasDerivedClone(IConcreteType declared)
    {
        return ((ConcreteType)declared).DerivedClone is not null;
    }

    public bool IsCloneConversion(ICastOperator conversion)
    {
        return (CastOperator)conversion is { CopiesClone: true } or { ClonesThrough: not null };
    }

    public IMistType SelfType(IConcreteType declared)
    {
        var parameters = ((ConcreteType)declared).TypeParametersList;

        return parameters.Count == 0 ? declared : interner.GetOrCreateConstructedType(declared, parameters);
    }

    public IMistType Close(IMistType declared)
    {
        substitution ??= TypeSubstitution.ForReceiver(sourceType as ConstructedType);

        return substitution.Apply(declared, interner: null);
    }
}