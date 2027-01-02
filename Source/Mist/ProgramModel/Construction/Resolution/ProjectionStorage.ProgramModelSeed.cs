using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal interface IProjectionStorage
{
    bool CompletesStorage { get; }
    void CompleteStorage(IConcreteType declaration);
    IEnumerable<IMistType> StoredTypes(IConcreteType declaration);
}

internal static class ProjectionStorage
{
    public static void Prepare(IMistType argument, IProjectionStorage storage)
    {
        if(storage.CompletesStorage)
        {
            Visit(argument, [], storage);
        }
    }

    private static void Visit(IMistType argument, HashSet<IConcreteType> seen, IProjectionStorage storage)
    {
        var definition = argument is IConstructedType closed ? closed.Definition : argument;
        if(definition is not IConcreteType declaration || declaration.Modifiers.IsIntrinsic || !seen.Add(declaration))
        {
            return;
        }

        storage.CompleteStorage(declaration);
        if(declaration is IClassType { Modifiers.IsReadonly: false })
        {
            return;
        }

        if(declaration.BaseType is { } parent)
        {
            Visit(parent, seen, storage);
        }

        foreach(var stored in storage.StoredTypes(declaration))
        {
            Visit(stored, seen, storage);
        }
    }
}