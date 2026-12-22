using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// <see cref="TypeParameterReach.Carried"/>, read once per type. An instance must not outlive the survey
/// that made it: the answer depends on the <see cref="SlotRoutes"/> in force, which the types do not name.
/// </summary>
internal sealed class CarriedParameters
{
    private readonly Dictionary<IMistType, IReadOnlyList<TypeParameter>> known = new(ReferenceEqualityComparer.Instance);

    public IReadOnlyList<TypeParameter> Of(IMistType type)
    {
        if(!known.TryGetValue(type, out var carried))
        {
            carried = TypeParameterReach.Carried(type);
            known.Add(type, carried);
        }

        return carried;
    }
}