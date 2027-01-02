using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Construction.Members;

internal enum ModifierRefusal
{
    ConflictingDisciplines,
    StampableOffStruct,
    PureAndLocal,
    ReadonlyImpliedByPure,
    MisplacedPurity,
    LocalWithoutInstance,
    AsyncOnType,
    RefOnOperator,
    SealedOnOperator,
    ReadonlyOnOperator,
    OwnedOnOperator,
    AffineOnOperator,
    RefOnField,
}

internal sealed class ModifierFinding(ModifierRefusal refusal, string written, string place, string hint)
{
    public ModifierFinding(ModifierRefusal refusal)
        : this(refusal, string.Empty, string.Empty, string.Empty)
    {
    }

    public ModifierRefusal Refusal { get; } = refusal;

    public string Written { get; } = written;

    public string Place { get; } = place;

    public string Hint { get; } = hint;
}

internal sealed class ModifierJudgment(
    Accessibility accessibility, bool isReadonly, bool isPure, bool isLocal, bool returnsReadonlyRef, IReadOnlyList<ModifierFinding> findings)
{
    public Accessibility Accessibility { get; } = accessibility;

    public bool IsReadonly { get; } = isReadonly;

    public bool IsPure { get; } = isPure;

    public bool IsLocal { get; } = isLocal;

    public bool ReturnsReadonlyRef { get; } = returnsReadonlyRef;

    public IReadOnlyList<ModifierFinding> Findings { get; } = findings;
}