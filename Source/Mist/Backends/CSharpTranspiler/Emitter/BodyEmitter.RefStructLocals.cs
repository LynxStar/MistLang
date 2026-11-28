using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    /// <summary>
    /// C# holds no ref struct across an await, and a release at the end of the scope would. So a releasable ref struct local in
    /// async code is released after its last use before the block's first await (<see cref="LentLocationDecision.AsyncRegion"/>),
    /// where those statements declare nothing the rest of the block reads; anywhere else a task its scope waits for is completed
    /// in place, as a synchronous member's is.
    /// </summary>
    private static void EmitHeldRefStruct(
        IReadOnlyList<Statement> statements, int index, List<(string?, string)> held, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(LentLocationDecision.AsyncRegion(statements, index) is (var end, null) && !Declares(statements, index + 1, end))
        {
            var region = statements.Skip(index + 1).Take(end - index).ToList();
            Blocking(() => EmitWrapped(held, 0, () => EmitStatements(region, 0, writer, diagnostics), writer));
            EmitStatements(statements, end + 1, writer, diagnostics);
            return;
        }

        Blocking(() => EmitWrapped(held, 0, () => EmitStatements(statements, index + 1, writer, diagnostics), writer));
    }

    private static bool Declares(IReadOnlyList<Statement> statements, int from, int end)
    {
        return statements.Skip(from).Take(end - from + 1).Any(statement => statement is LocalDeclarationStatement or TupleDeconstructionStatement or LocalFunctionStatement);
    }

    private static void Blocking(Action emit)
    {
        var enclosing = blockingAwaits;
        blockingAwaits = true;

        try
        {
            emit();
        }
        finally
        {
            blockingAwaits = enclosing;
        }
    }
}