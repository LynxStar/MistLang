using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class SlotReach
{
    /// <summary>
    /// What <paramref name="write"/> writes for a member of <paramref name="owner"/> outside any body: C# lets no lambda in a
    /// struct read its fields, so each hidden field a lambda there reads is copied out before the lambda is made.
    /// </summary>
    public static string HeldOutside(StructType owner, Func<string> write)
    {
        var slots = SlotRoutes.Carried(owner);
        var defaults = DefaultWitnesses.Stored(owner);
        var factories = ConstructorWitnesses.Stored(owner);
        var sources = new Dictionary<TypeParameter, string?>(ReferenceEqualityComparer.Instance);
        foreach(var slot in slots)
        {
            sources[slot] = held(SlotRoutes.Hidden(slot));
        }

        string written;
        using(new SlotReach(sources, every: false, "a lambda in a struct",
            [.. factories.Select(factory => (factory, held(ConstructorWitnesses.Name(factory))))],
            [.. defaults.Select(parameter => ((IMistType)parameter, held(DefaultConstraintWitness.Name(parameter))))]))
        {
            written = write();
        }

        var read = slots.Select(SlotRoutes.Hidden).Concat(defaults.Select(DefaultConstraintWitness.Name)).Concat(ConstructorWitnesses.Names(factories))
            .Where(name => written.Contains(held(name), StringComparison.Ordinal)).ToList();

        return read switch
        {
            [] => written,
            [var only] when written == held(only) => only,
            [var only] => $"{only} switch {{ var {held(only)} => {written} }}",
            _ => $"({string.Join(", ", read)}) switch {{ var ({string.Join(", ", read.Select(held))}) => {written} }}",
        };

        static string held(string name)
        {
            return $"{name}ǀheld";
        }
    }
}