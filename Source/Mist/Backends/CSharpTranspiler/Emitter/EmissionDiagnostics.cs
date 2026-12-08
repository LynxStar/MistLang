using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Members;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class EmissionDiagnostics
{
    [ThreadStatic]
    private static Scope? current;

    public static IDisposable Enter(DiagnosticBag diagnostics, SyntaxNode? node = null, bool collectSlots = false)
    {
        var enclosing = current;
        var scope = new Scope(diagnostics, node ?? enclosing?.Node, enclosing, collectSlots);
        current = scope;
        return scope;
    }

    public static void RefuseSlot(Method method, SyntaxNode at, string reason, DiagnosticBag diagnostics)
    {
        if(current?.Slots is { } slots)
        {
            _ = slots.TryAdd(method.SourceDeclaration ?? method, (at, reason));
        }
        else
        {
            AsyncLentLocations.Refuse(method, at, reason, diagnostics);
        }
    }

    public static void MarkRefusedCall(Method method)
    {
        if(current?.Slots is { } slots)
        {
            slots[method.SourceDeclaration ?? method] = null;
        }
    }

    public static void FlushSlots()
    {
        if(current is { Slots: { } slots } scope)
        {
            foreach(var (method, refusal) in slots)
            {
                if(refusal is { } pending)
                {
                    AsyncLentLocations.Refuse(method, pending.At, pending.Reason, scope.Diagnostics);
                }
            }
        }
    }

    public static void RefuseImplicitDrop(Method drop)
    {
        if(current is { } scope)
        {
            AsyncLentLocations.Refuse(drop, scope.Node ?? drop.Body!.Node,
                "this implicit cleanup cannot pass a receiver cell to an awaited Drop", scope.Diagnostics);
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

    private sealed class Scope(DiagnosticBag diagnostics, SyntaxNode? node, Scope? enclosing, bool collectSlots) : IDisposable
    {
        public DiagnosticBag Diagnostics { get; } = diagnostics;

        public SyntaxNode? Node { get; } = node;

        public Dictionary<Method, (SyntaxNode At, string Reason)?>? Slots { get; } = collectSlots ? [] : enclosing?.Slots;

        public void Dispose()
        {
            current = enclosing;
        }
    }
}