namespace Mist.ProgramModel.Contracts.Types;

[Flags]
public enum TypeWalkRole
{
    TypeArgument = 1,
    DependentArgument = 1 << 1,
    Enclosing = 1 << 2,
    Constituent = 1 << 3,
    TupleElement = 1 << 4,
    FunctionInput = 1 << 5,
    Result = 1 << 6,
    Qualification = 1 << 7,
    RefinedBase = 1 << 8,
    AliasTarget = 1 << 9,
    SpreadOperand = 1 << 10,
    LiftedDomain = 1 << 11,
    PackElement = 1 << 12,

    Arguments = TypeArgument | DependentArgument,
    Structure = Arguments | Enclosing | Constituent | TupleElement | FunctionInput | Result
}

public sealed class TypeWalkShape(TypeWalkRole role, IReadOnlyList<IMistType> items, TypeWalkRole childRole = 0, IMistType? child = null, bool childFirst = false, bool isAlias = false)
{
    public TypeWalkRole Role { get; } = role;
    public IReadOnlyList<IMistType> Items { get; } = items;
    public TypeWalkRole ChildRole { get; } = childRole;
    public IMistType? Child { get; } = child;
    public bool ChildFirst { get; } = childFirst;
    public bool IsAlias { get; } = isAlias;
}

public interface ITypeWalkAdapter
{
    IEqualityComparer<IMistType> IdentityComparer { get; }
    TypeWalkShape? Describe(IMistType type);
    bool IsDependentArgument(IMistType owner, int ordinal);
    IMistType Rebuild(IMistType original, TypeWalkShape shape, IReadOnlyList<IMistType> items, IMistType child);
    bool IsUnknown(IMistType type);
    IMistType? Parameter(IMistType type);
    IMistType? PackRoot(IMistType type);
    bool IsDeclaration(IMistType type);
    IReadOnlyList<IMistType> Parameters(IMistType declaration);
    object? Capture(IMistType type);
}