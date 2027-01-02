using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Model.Scopes;

internal enum LookupReceiverKind
{
    None,
    Concrete,
    Open,
    Other,
}

internal sealed class MethodCandidate(
    IMethod method, IMistType? owner, int depth, IReadOnlyList<IConstructedType>? path,
    bool hasBody, bool isDeclared, bool isDerivedClone, bool hasNativeSlot, bool hasConstraintName)
{
    public IMethod Method { get; } = method;

    public IMistType? Owner { get; } = owner;

    public int Depth { get; } = depth;

    public IReadOnlyList<IConstructedType>? Path { get; } = path;

    public bool HasBody { get; } = hasBody;

    public bool IsDeclared { get; } = isDeclared;

    public bool IsDerivedClone { get; } = isDerivedClone;

    public bool HasNativeSlot { get; } = hasNativeSlot;

    public bool HasConstraintName { get; } = hasConstraintName;

    public bool IsAbstractInstance => Owner is IAbstractType && !Method.Modifiers.IsStatic;
}

internal sealed class MethodCandidateGroup(int depth)
{
    private readonly List<MethodCandidate> candidates = [];

    public int Depth { get; } = depth;

    public IReadOnlyList<MethodCandidate> Candidates => candidates;

    public void Add(
        IMethod method, IMistType? owner, IReadOnlyList<IConstructedType>? path,
        bool hasBody, bool isDeclared, bool isDerivedClone, bool hasNativeSlot, bool hasConstraintName)
    {
        candidates.Add(new MethodCandidate(
            method, owner, Depth, path, hasBody, isDeclared, isDerivedClone, hasNativeSlot, hasConstraintName));
    }
}

internal sealed class NativeFill(IMethod filler, IMethod slot)
{
    public IMethod Filler { get; } = filler;

    public IMethod Slot { get; } = slot;
}

internal sealed class MergedMethod(IMethod method, IReadOnlyList<IConstructedType>? path)
{
    public IMethod Method { get; } = method;

    public IReadOnlyList<IConstructedType>? Path { get; } = path;
}

internal interface IMethodGroupFacts
{
    string? SignatureOf(MethodCandidate candidate);

    string? ClosedSignatureOf(MethodCandidate candidate);

    string? PathSignatureOf(MethodCandidate candidate);

    IReadOnlyList<string> ConditionsOf(MethodCandidate candidate);

    IReadOnlyList<string> ConditionsAlongPath(MethodCandidate candidate);

    bool AreSetApart(MethodCandidate left, MethodCandidate right);

    bool AreRelated(MethodCandidate left, MethodCandidate right);

    bool FillsSlot(MethodCandidate candidate);

    IMistType ClosedOwnerOf(MethodCandidate candidate);

    bool AreSameClosing(IMistType left, IMistType right);

    bool HasCompetingAnswers(MethodCandidate candidate);

    bool NeedsNamedClosing(MethodCandidate candidate, IMistType closing);

    IReadOnlyList<NativeFill> NativeFillsOf(MethodCandidate candidate);

    IReadOnlyList<IMethod> HiddenBy(MethodCandidate candidate);

    IMethod? OverriddenBy(MethodCandidate candidate);

    IMethod AtClosing(IMethod method, IMistType closing);

    IMethod ForConstraintPath(IMethod method);
}