using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Waits;

internal sealed record AnalyzedProgram(ClosedProgram Program, ImmutableHashSet<MethodKey> Waiting, ImmutableHashSet<IMistType> WaitingFunctions);

internal static class WaitAnalysis
{
    public static AnalyzedProgram Run(ClosedProgram program)
    {
        var waiting = ProgramFacts.Waits(program);
        var rewrite = new Rewriter(waiting);
        var declarations = program.Declarations.Select(type => type with
        {
            Members = [.. type.Members.Select(member => member with { Body = rewrite.Body(member.Body) })],
        });
        return new AnalyzedProgram(program with { Declarations = [.. declarations] }, waiting.Members, waiting.Types);
    }

    private sealed class Rewriter(IWaitFacts waiting)
    {
        public LoweredBody Body(LoweredBody body)
        {
            return new LoweredBody(body.Origin, body.Parameters, body.Self, Block(body.Block), body.References);
        }

        private LoweredBlock Block(LoweredBlock block)
        {
            var copy = new LoweredBlock(block.Origin);
            copy.Statements.AddRange(block.Statements.Select(Step));
            return copy;
        }

        private LoweredStatement Step(LoweredStatement step)
        {
            return step switch
            {
                LoweredBlock block => Block(block),
                Declare { Initial: { } initial } declare when waiting.Suspends(initial) => new Suspend(declare.Origin, initial, declare.Local),
                Declare { Initial: { } initial } declare => new Declare(declare.Origin, declare.Local, Made(initial)),
                Evaluate evaluate when waiting.Suspends(evaluate.Operation) => new Suspend(evaluate.Origin, evaluate.Operation, null),
                Evaluate evaluate => new Evaluate(evaluate.Origin, Made(evaluate.Operation)),
                Branch branch => new Branch(branch.Origin, branch.Condition, Block(branch.Then), branch.Otherwise is null ? null : Block(branch.Otherwise)),
                Loop loop => new Loop(loop.Origin, Block(loop.Body)),
                OnExit held => new OnExit(held.Origin!, Block(held.During), Block(held.Cleanup)),
                Release release => new Release(release.Origin!, release.Target, Block(release.Action)),
                _ => step,
            };
        }

        private Operation Made(Operation operation)
        {
            return operation switch
            {
                MakeFunction made => new MakeFunction(made.Origin!, Function(made.Function, made.Type), made.Type),
                Start started => new Start(started.Origin!, Function(started.Work, null), started.Type),
                _ => operation,
            };
        }

        private LoweredFunction Function(LoweredFunction function, IMistType? type)
        {
            return new LoweredFunction(function.Origin, function.Parameters, Block(function.Block), function.Result, function.Captures,
                waiting.Waits(function, type));
        }
    }
}