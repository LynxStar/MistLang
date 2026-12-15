using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed class SpecializedSlot : TypeParameter
{
    public SpecializedSlot(TypeParameter slot)
        : base(slot.Name, slot.Ordinal, slot.Scope, slot.DeclaringType)
    {
        DeclaringMethod = slot.DeclaringMethod;
        Domain = slot.Domain;
        IsDependent = slot.IsDependent;
        Refinement = slot.Refinement;
        RefinementNode = slot.RefinementNode;
    }
}