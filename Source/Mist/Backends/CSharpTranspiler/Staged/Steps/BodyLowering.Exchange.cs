using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private void LowerSwap(SwapExpression swap)
    {
        var places = new Dictionary<Expression, Place>(ReferenceEqualityComparer.Instance);
        var reads = new Dictionary<Expression, Operand>(ReferenceEqualityComparer.Instance);
        foreach(var (phase, side, _) in facts.Content.Stores(swap))
        {
            var source = side.Target.Source;
            switch(phase)
            {
                case StorePhase.Acquire:
                    _ = Supported(TypeOf(source), "swap slot");
                    places[source] = Acquire(side.Target, retain: true, backing: side.Backing)
                        ?? throw new UnsupportedConstructException($"swap: locations {swap.Left.GetType().Name} and {swap.Right.GetType().Name}");
                    break;

                case StorePhase.ReadOld:
                    reads[source] = Capture(new Read(side.Old, places[source]));
                    break;

                case StorePhase.Store:
                    Emit(new Store(swap, places[source], reads[side.Peer!]));
                    break;

                case StorePhase.TransferState:
                    SwapFlags(swap);
                    break;

                default:
                    throw new InvalidOperationException($"Unexpected swap phase {phase}.");
            }
        }
    }

    private void SwapFlags(SwapExpression swap)
    {
        var changes = new List<Store>();
        foreach(var side in duties.SwappedAt(swap))
        {
            if(!flags.TryGetValue(side.Owner, out var target))
            {
                continue;
            }

            var held = side.Holding switch
            {
                OwnershipState.Owned => Answer(swap, true),
                OwnershipState.Unowned => Answer(swap, false),
                _ when side.Source is not null && flags.TryGetValue(side.Source, out var source) => Snapshot(new LocalValue(swap, source)),
                _ => throw new UnsupportedConstructException("swap: source ownership unavailable"),
            };
            changes.Add(new Store(swap, new LocalPlace(swap, target), held));
        }

        changes.ForEach(Emit);
    }
}