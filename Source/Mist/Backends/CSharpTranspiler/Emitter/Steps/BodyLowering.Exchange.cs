using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

internal sealed partial class BodyLowering
{
    private void LowerSwap(StepScope frame, SwapExpression swap)
    {
        var places = new Dictionary<Expression, WriteTarget>(ReferenceEqualityComparer.Instance);
        var reads = new Dictionary<Expression, Operand>(ReferenceEqualityComparer.Instance);
        foreach(var (phase, side, _) in facts.Content.Stores(swap))
        {
            var source = side.Destination.Source;
            switch(phase)
            {
                case WritePhase.Acquire:
                    _ = Supported(TypeOf(source), "swap slot");
                    places[source] = Destination(frame, side)
                        ?? throw new UnsupportedConstructException($"swap: locations {swap.Left.GetType().Name} and {swap.Right.GetType().Name}");
                    break;

                case WritePhase.ReadOld:
                    reads[source] = Capture(places[source].Read(side.OldRead));
                    break;

                case WritePhase.Store:
                    Emit(places[source].Store(swap, reads[side.Peer!.Source]));
                    break;

                case WritePhase.TransferState:
                    SwapFlags(swap);
                    break;

                default:
                    throw new InvalidOperationException($"Unexpected swap phase {phase}.");
            }
        }
    }
}