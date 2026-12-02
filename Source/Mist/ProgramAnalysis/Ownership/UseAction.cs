namespace Mist.ProgramAnalysis.Ownership;

internal enum UseAction
{
    Read,

    Write,

    LiveView,

    Freeze,

    Borrow,

    SlotBorrow,

    Move,

    Replace,

    Exchange,

    End,
}