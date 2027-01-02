using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal sealed class CallTargetingSite<T>(
    IReadOnlyList<T> candidates, IReadOnlyList<ExpressionNode> written, TypeInterner interner,
    ConstructedType? receiver, IReadOnlyDictionary<T, IReadOnlyList<ConstructedType>>? paths,
    IReadOnlyList<IMistType>? typeArguments, Func<IOverload, IReadOnlyList<IMistType>?>? statedFor,
    IMistType? sourceReceiver) : ICallTargeting
    where T : class, IOverload
{
    private TypeSubstitution substitution = TypeSubstitution.Empty;
    public CallForm BindingForm { get; private set; } = CallForm.Empty;
    public int Count => candidates.Count;
    public int ArgumentCount => written.Count;
    public bool Explicit => typeArguments is not null;

    public IReadOnlyList<IParameter> Parameters(int candidate)
    {
        return candidates[candidate].ParametersList;
    }

    public IReadOnlyList<ITypeParameter> TypeParameters(int candidate)
    {
        return candidates[candidate].TypeParametersList;
    }

    public IReadOnlyList<IMistType>? Stated(int candidate)
    {
        return statedFor?.Invoke(candidates[candidate]) ?? typeArguments;
    }

    public void Path(int sole)
    {
        substitution = TypeSubstitution.ForPath(receiver,
            sole >= 0 && paths is not null ? paths.GetValueOrDefault(candidates[sole]) : null, interner);
    }

    public void Associate()
    {
        substitution = substitution.WithAssociatedTypes(sourceReceiver, interner);
    }

    public void AssociateCandidate(int sole)
    {
        substitution = substitution.WithAssociatedTypes(sourceReceiver, candidates[sole], interner);
    }

    public void Extend(int sole, IReadOnlyList<IMistType> stated)
    {
        substitution = substitution.Extend(TypeSubstitution.ForMethod(candidates[sole], stated));
    }

    public void Form(int sole)
    {
        BindingForm = CallForm.ForBinding(candidates[sole].ParametersList, substitution, written, interner);
    }
}