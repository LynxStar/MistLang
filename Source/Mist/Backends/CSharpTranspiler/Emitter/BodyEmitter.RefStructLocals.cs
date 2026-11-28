using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static bool mistAsync;

    [ThreadStatic]
    private static int releasing;

    [ThreadStatic]
    private static List<ReleasePoint>? releasePoints;

    private static bool HoldsRefStruct(LocalDeclarationStatement declaration)
    {
        return RefStructs.Is(declaration.Local.Type) && (!blockingAwaits || releasing > 0);
    }

    /// <summary>
    /// Mist-async code releases the local where <see cref="LentLocationDecision.AsyncRegion"/> says, the statements up to
    /// that point completing in place only the calls the backend made async. Code that is synchronous in Mist completes every
    /// task its scope waits for in place, so the release stays at the end of the scope.
    /// </summary>
    private static void EmitHeldRefStruct(
        IReadOnlyList<Statement> statements, int index, List<(string?, string)> held, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(!mistAsync || LentLocationDecision.AsyncRegion(statements, index) is not (var end, null))
        {
            Blocking(() => EmitWrapped(held, 0, () => EmitStatements(statements, index + 1, writer, diagnostics), writer));
            return;
        }

        if(LentLocationDecision.Declares(statements, index + 1, end))
        {
            EmitReleasedAt(statements, index, end + 1, held, writer, diagnostics);
            return;
        }

        var region = statements.Skip(index + 1).Take(end - index).ToList();
        releasing++;

        try
        {
            Blocking(() => EmitWrapped(held, 0, () => EmitStatements(region, 0, writer, diagnostics), writer));
        }
        finally
        {
            releasing--;
        }

        EmitStatements(statements, end + 1, writer, diagnostics);
    }

    private static void EmitReleasedAt(
        IReadOnlyList<Statement> statements, int index, int at, List<(string?, string)> held, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var points = releasePoints ??= [];
        var point = new ReleasePoint(statements, at, held, points.Find(pending => ReferenceEquals(pending.Statements, statements))?.Blocking ?? blockingAwaits);
        points.Add(point);
        blockingAwaits = true;
        releasing++;

        try
        {
            EmitStatements(statements, index + 1, writer, diagnostics);
        }
        finally
        {
            releasing--;
        }

        if(points.Remove(point))
        {
            throw new InvalidOperationException("ICE: a ref struct local's release point was never emitted.");
        }
    }

    private static void EmitReleasePoint(IReadOnlyList<Statement> statements, int at, CSharpWriter writer)
    {
        if(releasePoints?.Find(pending => ReferenceEquals(pending.Statements, statements) && pending.At == at) is not { } point)
        {
            return;
        }

        _ = releasePoints.Remove(point);
        foreach(var (flag, release) in point.Held)
        {
            EmitGuarded(flag, release, writer);
        }

        if(!releasePoints.Exists(pending => ReferenceEquals(pending.Statements, statements)))
        {
            blockingAwaits = point.Blocking;
        }
    }

    private static void EmitAsMistAsync(bool asynchronous, Action emit)
    {
        var enclosing = mistAsync;
        mistAsync = asynchronous;

        try
        {
            emit();
        }
        finally
        {
            mistAsync = enclosing;
        }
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

    private sealed record ReleasePoint(IReadOnlyList<Statement> Statements, int At, IReadOnlyList<(string? Flag, string Release)> Held, bool Blocking);
}