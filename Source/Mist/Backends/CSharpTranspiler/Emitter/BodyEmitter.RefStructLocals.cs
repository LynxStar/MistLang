using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static bool mistAsync;

    [ThreadStatic]
    private static bool promotedInPlace;

    private static bool CompletesInPlace => blockingAwaits || promotedInPlace;

    private static bool HoldsRefStruct(LocalDeclarationStatement declaration)
    {
        return RefStructs.Is(declaration.Local.Type) && !blockingAwaits;
    }

    /// <summary>
    /// A ref struct local is released at the end of its scope (drop-semantics 4.1), and C# holds none across an await. In code
    /// asynchronous in Mist its scope reaches no await (<see cref="LentLocationDecision.AcrossAwait"/>), so only a call the
    /// backend promoted, which Mist runs synchronously, completes in place there; in code synchronous in Mist every task the
    /// scope waits for completes in place, Mist suspending nowhere in it.
    /// </summary>
    private static void EmitHeldRefStruct(
        IReadOnlyList<Statement> statements, int index, List<(string?, string)> held, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var enclosing = (blockingAwaits, promotedInPlace);
        blockingAwaits |= !mistAsync;
        promotedInPlace = true;

        try
        {
            EmitWrapped(held, 0, () => EmitStatements(statements, index + 1, writer, diagnostics), writer);
        }
        finally
        {
            (blockingAwaits, promotedInPlace) = enclosing;
        }
    }

    private static void EmitAsMistAsync(bool asynchronous, Action emit)
    {
        var enclosing = (mistAsync, promotedInPlace);
        mistAsync = asynchronous;
        promotedInPlace = false;

        try
        {
            emit();
        }
        finally
        {
            (mistAsync, promotedInPlace) = enclosing;
        }
    }
}