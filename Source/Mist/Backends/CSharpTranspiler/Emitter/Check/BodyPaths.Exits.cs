using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramAnalysis.Content;

namespace Mist.Backends.CSharpTranspiler.Emitter.Check;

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
            // An exit describes a temporary if produced. Its reserved slot stays empty on the other paths.
            var empty = duty.Key is LoweredLocal { Kind: LoweredLocalKind.Temporary } local && cells[slots[local]] == Unset && duties.Fills(owner, owner);
            if(empty ? value == Yes : (value == Yes && state.IsUnowned) || (value == No && state.IsOwned))
            {
                report(BodyRule.ReleasedExactlyOnce, $"ownership of {duty.Name} disagrees with the source at an exit");
            }
        }
    }
}