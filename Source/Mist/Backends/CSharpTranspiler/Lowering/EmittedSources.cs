using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The Mist source this backend writes C# for: all of it except a type the CLR stores as one of its own, whose Mist
/// bodies serve the language rules and other backends (<see cref="ConcreteType.IsTargetStored"/>).
/// </summary>
internal static class EmittedSources
{
    public static bool IsStored(MistType? type)
    {
        return type is ConcreteType { IsTargetStored: true };
    }

    public static IEnumerable<MistType> Types(ProgramModelClass model)
    {
        return SourceTypes.Of(model).Where(type => !IsStored(type));
    }

    public static IEnumerable<SourceRoot> Bodies(ProgramModelClass model)
    {
        return StaticDefaults.Bodies(model).Where(root => !IsStored(root.Owner));
    }
}