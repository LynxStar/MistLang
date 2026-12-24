using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Members;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class EmissionDiagnostics
{
    [ThreadStatic]
    private static Scope? current;

    public static IDisposable Enter(DiagnosticBag diagnostics, SyntaxNode? node = null)
    {
        var enclosing = current;
        var scope = new Scope(diagnostics, node ?? enclosing?.Node, enclosing);
        current = scope;
        return scope;
    }

    public static DiagnosticBag Ambient => current?.Diagnostics ?? new DiagnosticBag();


    public static void RefuseImplicitDrop(Method drop)
    {
        if(current is { } scope)
        {
            AsyncLentLocations.Refuse(drop, scope.Node ?? drop.Body!.Node,
                "this implicit cleanup cannot pass a receiver cell to an awaited Drop", scope.Diagnostics);
        }
    }

    public static void RefuseStructDefault(Method method)
    {
        if(current is { } scope)
        {
            AsyncStructReceiver.RefuseDefault(method, scope.Node ?? method.Body!.Node, scope.Diagnostics);
        }
    }

    public static string Fallback(string kind, string detail, string comment)
    {
        if(current is { } scope)
        {
            Report(scope.Diagnostics, kind, detail, scope.Node);
        }

        return comment;
    }

    public static void RefuseOnce(MistDiagnostic refusal, params SlotValue[] arguments)
    {
        if(current is not { Node: { } node } scope
            || !scope.Diagnostics.Admitted.Any(reported => reported.Number == refusal.Number && reported.Location == DiagnosticHelper.ResolveLocation(node, node.Span).Location))
        {
            Refuse(refusal, arguments);
        }
    }

    public static void Refuse(MistDiagnostic refusal, params SlotValue[] arguments)
    {
        if(current is { Node: { } node } scope)
        {
            scope.Diagnostics.ReportAtNodeTyped(refusal, node, null, arguments);
        }
        else if(current is { } rootless)
        {
            rootless.Diagnostics.Admit(DiagnosticFactory.Create(
                refusal, new OriginResolution(new Absent(AbsenceReason.SyntheticWithoutRoot), []), PipelineStage.Backend, [.. arguments]));
        }
    }

    public static void Report(DiagnosticBag diagnostics, string kind, string detail, SyntaxNode? node = null)
    {
        node ??= current?.Node;
        var origin = node is null
            ? new OriginResolution(new Absent(AbsenceReason.SyntheticWithoutRoot), [])
            : DiagnosticHelper.ResolveLocation(node, node.Span);
        var operation = new EnumValue(kind);
        var subject = new NameValue(detail);
        diagnostics.Admit(DiagnosticFactory.Create(BackendDiagnostics.EmissionFallback,
            origin with { Frames = [.. origin.Frames, new InvariantFrame(operation, subject)] }, PipelineStage.Backend,
            [operation, subject]));
    }

    private sealed class Scope(DiagnosticBag diagnostics, SyntaxNode? node, Scope? enclosing) : IDisposable
    {
        public DiagnosticBag Diagnostics { get; } = diagnostics;

        public SyntaxNode? Node { get; } = node;

        public void Dispose()
        {
            current = enclosing;
        }
    }
}