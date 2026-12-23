using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    private readonly Dictionary<MemberType, HashSet<string>> copyNames = [];

    /// <summary>
    /// Whether every copy the type names is emitted. Closing a member that no emitted code writes still interns the
    /// unions of that closing, and over a type nested in its own generic those name copies one level past the last admitted one.
    /// </summary>
    public static bool NamesOnlyCopies(IMistType type)
    {
        return active is not { types.Count: > 0 } plan || SlotSensitivity.Constructed(type).All(plan.IsCopied);
    }

    private bool IsCopied(ConstructedType constructed)
    {
        if(NameOf(constructed) is not { } name || constructed.Definition is not MemberType definition)
        {
            return true;
        }

        if(!copyNames.TryGetValue(definition, out var names))
        {
            names = types[definition].Select(Name).ToHashSet(StringComparer.Ordinal);
            copyNames.Add(definition, names);
        }

        return names.Contains(name);
    }
}