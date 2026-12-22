namespace Mist.ProgramAnalysis.Ownership;

internal enum UseRole
{
    Operand,

    Receiver,

    Installed,

    Reborrow,
}