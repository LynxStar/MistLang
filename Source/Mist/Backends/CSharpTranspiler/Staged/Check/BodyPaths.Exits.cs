using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;

namespace Mist.Backends.CSharpTranspiler.Staged.Check;

internal sealed partial class BodyPaths
{
    private readonly HashSet<LoweredStatement> cleanup = [];

    private void Failure(LoweredStatement step, Operation operation, char[] cells, Flow flow)
    {
        var exit = duties.FailureOf(operation, cleanup.Contains(step));
        if(exit.CanFail)
        {
            CheckExit(exit, cells);
            _ = flow[Exit.Throw].Add(new string(cells));
        }
    }

    private void CheckExit(ExitSchedule exit, char[] cells)
    {
        foreach(var (owner, state) in exit.Holdings)
        {
            if(!flags.TryGetValue(owner, out var flag) || !own.TryGetValue(flag, out var duty))
            {
                continue;
            }

            var value = cells[slots[flag]];
            if((value == Yes && state == OwnershipState.Unowned) || (value == No && state == OwnershipState.Owned))
            {
                report(BodyRule.ReleasedExactlyOnce, $"ownership of {duty.Name} disagrees with the source at an exit");
            }
        }
    }
}