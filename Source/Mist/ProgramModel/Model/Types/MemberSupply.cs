namespace Mist.ProgramModel.Model.Types;

/// <summary>
/// Fills in a type's members when something first reads them, so a type no program names costs only its shell. What
/// it supplies may depend on the declaration alone, never on which types were read before it.
/// </summary>
internal abstract class MemberSupply
{
    public abstract void Supply(MemberType type, MemberParts part);
}

[Flags]
internal enum MemberParts
{
    None = 0,
    Requirements = 1,
    Names = 2,
    Declarations = 4,
    Attributes = 8,
    SlotRestatements = 16,
    DropKind = 32,
    All = Requirements | Names | Declarations | Attributes | SlotRestatements | DropKind,
}