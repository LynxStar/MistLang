using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Waits;

internal sealed record AnalyzedProgram(ClosedProgram Program, ImmutableHashSet<MethodKey> Waiting, ImmutableHashSet<IMistType> WaitingFunctions);

internal static class WaitAnalysis
{
    public static AnalyzedProgram Run(ClosedProgram program, IWaitFacts waiting)
    {
        var declarations = program.Declarations.Select(type => type with
        {
            Members = [.. type.Members.Select(member => member with { Body = new Rewriter(waiting, member.Signature.Key).Body(member.Body) })],
        });
        return new AnalyzedProgram(program with { Declarations = [.. declarations] }, waiting.Members, waiting.Types);
    }

    private sealed class Rewriter(IWaitFacts waiting, MethodKey owner)
    {
        public LoweredBody Body(LoweredBody body)
        {
            return new LoweredBody(body.Origin, body.Parameters, body.Self, Block(body.Block), body.References);
        }

        private LoweredBlock Block(LoweredBlock block)
        {
            return StepWalk.Rewrite(block, Step);
        }

        private LoweredStatement Step(LoweredStatement step)
        {
            return step switch
            {
                Declare { Initial: { } initial } declare when waiting.Suspends(owner, initial) => new Suspend(declare.Origin, initial, declare.Local),
                Declare { Initial: { } initial } declare => new Declare(declare.Origin, declare.Local, Made(initial)),
                Evaluate evaluate when waiting.Suspends(owner, evaluate.Operation) => new Suspend(evaluate.Origin, evaluate.Operation, null),
                Evaluate evaluate => new Evaluate(evaluate.Origin, Made(evaluate.Operation)),
                _ => step,
            };
        }

        private Operation Made(Operation operation)
        {
            return operation switch
            {
                MakeFunction made => new MakeFunction(made.Origin!, Function(made.Function, made.Type), made.Type) { Quoted = made.Quoted },
                Start started => new Start(started.Origin!, Function(started.Work, null), started.Type),
                _ => operation,
            };
        }

        private LoweredFunction Function(LoweredFunction function, IMistType? type)
        {
            return new LoweredFunction(function.Origin, function.Parameters, Block(function.Block), function.Result, function.Captures,
                waiting.Waits(owner, function, type));
        }
    }
}