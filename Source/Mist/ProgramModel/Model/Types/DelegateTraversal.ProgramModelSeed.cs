using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Model.Types;

internal enum DelegateGroup
{
    None,
    Methods,
    Operators,
    Constructors,
    CastOperators,
}

internal static class DelegateTraversal
{
    public static DelegateGroup First()
    {
        return DelegateGroup.Methods;
    }

    public static DelegateGroup After(DelegateGroup group, IMemberType owner)
    {
        return group switch
        {
            DelegateGroup.Methods => DelegateGroup.Operators,
            DelegateGroup.Operators when owner is IConcreteType => DelegateGroup.Constructors,
            DelegateGroup.Constructors => DelegateGroup.CastOperators,
            _ => DelegateGroup.None,
        };
    }
}