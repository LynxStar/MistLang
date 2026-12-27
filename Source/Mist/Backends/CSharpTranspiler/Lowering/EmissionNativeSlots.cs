using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class EmissionNativeSlots
{
    [ThreadStatic]
    private static HashSet<object>? fillers;

    public static IDisposable Enter(ProgramModelClass model)
    {
        return Enter(SourceTypes.Of(model).OfType<ConcreteType>(), model.TypeInterner);
    }

    public static IDisposable Enter(IEnumerable<ConcreteType> types, TypeInterner interner)
    {
        fillers = types.SelectMany(type => NativeSlotFills.Of(type, interner)).Select(fill => fill.Filler.Member)
            .ToHashSet(ReferenceEqualityComparer.Instance);
        return new Scope();
    }

    public static bool Fills(object member)
    {
        return fillers?.Contains(member) == true;
    }

    private sealed class Scope : IDisposable
    {
        public void Dispose()
        {
            fillers = null;
        }
    }
}