using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    public static void EmitSynchronousBlock(Block block, IEnumerable<string> parameterNames, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var enclosing = blockingAwaits;
        blockingAwaits = true;

        try
        {
            EmitBlock(block, parameterNames, writer, diagnostics);
        }
        finally
        {
            blockingAwaits = enclosing;
        }
    }

    internal static void EmitInTask(Expression operand, IReadOnlyList<(Expression Part, string Name)> bound, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var enclosing = blockingAwaits;
        var enclosingParts = boundParts;
        blockingAwaits = false;

        if(bound.Count > 0)
        {
            boundParts = new Dictionary<Expression, string>(enclosingParts ?? [], ReferenceEqualityComparer.Instance);
            foreach(var (part, name) in bound)
            {
                boundParts[part] = name;
            }
        }

        try
        {
            EmitExpression(operand, writer, diagnostics);
        }
        finally
        {
            blockingAwaits = enclosing;
            boundParts = enclosingParts;
        }
    }

    private static string Released(string name, IMistType type, bool full = false)
    {
        if(!TaskResult.Awaits(type))
        {
            return full ? $"{DropInsertion.DropChain(name, type)};" : $"{DropInsertion.ScopeExitChain(name, type)};";
        }

        return TaskReleases.Completion(name, type, blockingAwaits);
    }

    private static string ReleasedField(string old, IMistType type)
    {
        if(!TaskResult.IsTask(type) || TaskResult.IsValueTask(type))
        {
            return Released(old, type);
        }

        var present = TemporaryName();
        return $"if ({old} is {{ }} {present}) {{ {Released(present, type)} }}";
    }

    // A SYNC LAMBDA CANNOT BE AWAITED IN, and cannot be promoted either: its delegate type is
    // fixed by the position it fills, so making it async would change that type. The wait
    // therefore blocks. It is the one place this backend cannot honour a sync context with an
    // await, and it is safe here only because nothing installs a synchronization context.
    // The block becomes a lambda C# can run, since it is a body wanted as a value and C# has no
    // other way to spell one. A value task is CONSTRUCTED FROM that task rather than run
    // separately: ValueTask has no Run of its own, and wrapping is what its constructor is for.
    private static void EmitAsyncBlock(AsyncBlockExpression asyncBlock, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var awaits = AsyncLifts.NeedsAwait(asyncBlock.Body) || TaskReleases.OwesAwait(asyncBlock.Body);
        var run = awaits ? "System.Threading.Tasks.Task.Run(async () =>" : "System.Threading.Tasks.Task.Run(() =>";
        writer.Append(asyncBlock.IsValueTask ? $"new {TypeNameEmitter.Emit(asyncBlock.Type)}({run}" : run);
        writer.AppendLine();
        var blocking = blockingAwaits;
        blockingAwaits = !awaits;

        try
        {
            using(writer.Block())
            {
                EmitAsMistAsync(true, () => EmitReturningUnit(false, asyncBlock.Body, writer, diagnostics));
            }
        }
        finally
        {
            blockingAwaits = blocking;
        }

        writer.Append(asyncBlock.IsValueTask ? "))" : ")");
    }
}