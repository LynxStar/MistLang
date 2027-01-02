using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Contracts;

public interface IMemberTraversalAdapter
{
    IEqualityComparer<IMistType> IdentityComparer { get; }
    IMistType? Definition(IMistType edge);
    bool OwesDeclarations(IMistType type);
    IMistType? RuntimeBase(IEnumType type);
    IMistType? ResolveBase(IMistType type);
    IReadOnlyList<IMistType> EmptyAncestors { get; }
    IReadOnlyList<IConstructedType> EmptyPath { get; }
    IReadOnlyList<IConstructedType> Append(IReadOnlyList<IConstructedType> path, IConstructedType construction);
    IMistType Close(IReadOnlyList<IConstructedType> path, IConstructedType construction);
    bool SameContext(IMistType left, IMistType right);
    bool ComparesSlots(IMistType left, IMistType right);
    void AddTypeNames(IMistType type, int depth, IReadOnlyList<IConstructedType> path);
    void AddState(IMistType type, int depth, IReadOnlyList<IConstructedType> path);
    void AddMethods(IMistType type, int depth, IReadOnlyList<IConstructedType> path, bool instanceOnly);
}