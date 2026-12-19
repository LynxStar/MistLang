using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Expressions;

/// <summary>
/// A failed expression retains its inputs for analysis. A deferred diagnostic is a fallback, reported
/// only if analysis finds no positive owner in its inputs. A receiver diagnostic depends on the
/// receiver even when independent arguments are retained for analysis.
/// </summary>
internal sealed class ErrorExpression(
    SyntaxNode node, IReadOnlyList<Expression>? children = null, Diagnostic? deferredDiagnostic = null,
    IReadOnlyList<Expression>? fallbackInputs = null) : Expression(node)
{
    public IReadOnlyList<Expression> Children { get; } = children ?? [];

    public Diagnostic? DeferredDiagnostic { get; } = deferredDiagnostic;

    public IReadOnlyList<Expression> FallbackInputs => fallbackInputs ?? Children;

    public ClosingAmbiguity? ClosingAmbiguity { get; init; }

    // Contextual binding can still use the projected slot while analysis sees the failed access.
    public IMistType? FailedStorageType { get; init; }

    public bool IsReported => DeferredDiagnostic is null && ClosingAmbiguity is null;

    public override IMistType Type { get; } = ErrorType.Instance;
}

internal readonly record struct ClosingAmbiguity(string Name, IMistType? Receiver, IReadOnlyList<IMistType> Closings);