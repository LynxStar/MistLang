using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis;

internal sealed class AnalysisContext(
    ProgramModelClass model,
    AnalysisScope scope,
    IReadOnlyList<object> nodes,
    IReadOnlyDictionary<object, SourceRoot> roots,
    IReadOnlyDictionary<object, Expression> assignedBy,
    IReadOnlySet<string> sourcePaths,
    DiagnosticBag diagnostics,
    string analyzerId,
    IReadOnlyDictionary<CastOperator, ConversionRefusal> conversionRefusals,
    FlowGraphs graphs,
    AnalysisModel? scopedModel = null,
    AnalysisScope? program = null,
    ExpressionFailures? failures = null,
    SlotRefinements? refinements = null,
    PurityInference? purity = null)
{
    private readonly ExpressionFailures failures = failures ?? new();

    private readonly DiagnosticBag diagnostics = Announce(diagnostics);

    private readonly HashSet<SyntaxNode> reported = new(ReferenceEqualityComparer.Instance);

    public AnalysisModel Model { get; } = scopedModel ?? new AnalysisModel(graphs.Clones, model, scope, sourcePaths);

    public FlowGraphs Graphs { get; } = graphs;

    internal IReadOnlySet<object> DeferredConstructorWrites => field ??= ReadonlyStorage.DeferredConstructorWrites(this);

    public PurityInference Purity => field ??= purity ?? new PurityInference(this);

    public SlotRefinements Refinements { get; } = refinements ?? new();

    /// <summary>
    /// Every type and body with Mist source, whatever this scope judges. A rule that follows calls reads
    /// it, because the callers of a body in scope sit wherever they sit: a clone's body is called from the
    /// program, and the program's from a clone.
    /// </summary>
    public AnalysisScope Program { get; } = program ?? scope;

    public IReadOnlyList<MistType> Types { get; } = scope.Types;

    public IReadOnlyList<SourceRoot> Bodies { get; } = scope.Bodies;

    public IReadOnlyList<ExtensionBlock> Extensions { get; } = scope.Extensions;

    public IReadOnlyList<ConformanceDeclaration> Conformances { get; } = scope.RestrictToScope ? [] : model.ConformancesList;

    public IReadOnlyList<TypeNaming> Namings { get; } = scope.Namings;

    public IReadOnlyList<object> Nodes { get; } = nodes;

    /// <summary>
    /// The projects the compilation is made of, in the program pass only: a rule about a project as a
    /// whole has nothing to say again for each cloned type or conversion the runner re-analyzes.
    /// </summary>
    public IReadOnlyList<MistAssembly> Projects => scope.RestrictToScope
        ? []
        : [.. model.Assemblies.Where(assembly => assembly.Kind is MistAssemblyKind.Self or MistAssemblyKind.Reference)];

    public IReadOnlyDictionary<CastOperator, ConversionRefusal> ConversionRefusals { get; } = conversionRefusals;

    public bool HasErrors => diagnostics.HasErrors;

    private static DiagnosticBag Announce(DiagnosticBag diagnostics)
    {
        diagnostics.Stage = PipelineStage.Analysis;
        return diagnostics;
    }

    /// <summary>
    /// The model has no binder scope chain. Use the walked root's owner; top-level statements,
    /// extension blocks and unwalked nodes have none.
    /// </summary>
    public MistType? OwnerOf(object node)
    {
        return roots.TryGetValue(node, out var root) ? root.Owner : null;
    }

    public FlowGraph GraphOf(SourceRoot root)
    {
        return GraphOf(root.Root);
    }

    public FlowGraph GraphOf(object root)
    {
        return Graphs.GraphOf(root);
    }

    public object? MemberOf(object node)
    {
        return roots.TryGetValue(node, out var root) ? root.Member : null;
    }

    public Scope? ScopeOf(object node)
    {
        return roots.TryGetValue(node, out var root) ? root.Scope : null;
    }

    public object? RootOf(object node)
    {
        return roots.TryGetValue(node, out var root) ? root.Root : null;
    }

    public MistAssembly? AssemblyOf(object node)
    {
        return roots.TryGetValue(node, out var root) ? root.Assembly : null;
    }

    /// <summary>
    /// Answered from the assignment holding the node as its target, and read for everything else. The
    /// model records no direction on an expression that can be a target -- see
    /// <see cref="PropertyReferenceExpression"/> -- so this is the one place it is derived, and a
    /// <c>??=</c> or compound target is both, since it is read before it is written.
    /// </summary>
    public AccessDirection DirectionOf(object node)
    {
        if(!assignedBy.TryGetValue(node, out var assignment) || StorageLocations.ReturnedReference(node) is not null)
        {
            return AccessDirection.Read;
        }

        return AssignmentDirection(assignment);
    }

    public static void RecordAssignment(Dictionary<object, Expression> assignedBy, AssignmentExpression assignment)
    {
        assignedBy[assignment.Target] = assignment;
        if(assignment.Target is SpreadExpression spread)
        {
            assignedBy[spread.Operand] = assignment;
        }
    }

    public static AccessDirection AssignmentDirection(Expression assignment)
    {
        return assignment is AssignmentExpression { IsCoalescing: false } ? AccessDirection.Write : AccessDirection.ReadWrite;
    }

    public bool IsInSource(SyntaxNode node)
    {
        return DiagnosticHelper.ResolveLocation(node).Location.Path is { } path
            && sourcePaths.Contains(path)
            && (scope.Boundary?.Contains(node) ?? true);
    }

    /// <summary>
    /// Reports a finding about values whose types can be judged. The indeterminate ErrorType guard
    /// does not establish ownership: deferred fallbacks use only positive evidence from
    /// <see cref="ExpressionFailures"/> and report when no owner exists.
    /// </summary>
    public void Report(
        MistDiagnostic descriptor,
        SyntaxNode at,
        IReadOnlyList<Expression> about,
        params ReadOnlySpan<SlotValue> args)
    {
        if(about.Any(expression => expression.Type is ErrorType || failures.Of(expression)) || (scope.Boundary is { } boundary && !boundary.Contains(at)))
        {
            return;
        }

        _ = reported.Add(at);
        diagnostics.ReportAtNodeTyped(descriptor, at, analyzerId, args);
    }

    /// <summary>
    /// A newtype's scope holds its source's declaration and its own, so <see cref="Report"/> drops a finding at a with
    /// block written for the newtype. Only a finding that leaves the block without a valid C# implementation is made here.
    /// </summary>
    public void ReportAtConformance(MistDiagnostic descriptor, ConformanceDeclaration conformance, params ReadOnlySpan<SlotValue> args)
    {
        if(scope.Boundary is not null && !Types.Contains(conformance.ConformingType))
        {
            return;
        }

        _ = reported.Add(conformance.DeclarationNode);
        diagnostics.ReportAtNodeTyped(descriptor, conformance.DeclarationNode, analyzerId, args);
    }

    public bool HasReported(SyntaxNode at)
    {
        return reported.Contains(at);
    }

    public void ReportRelated(
        MistDiagnostic descriptor,
        SyntaxNode at,
        IReadOnlyList<Expression> about,
        ImmutableArray<RelatedLocation> related,
        params ReadOnlySpan<SlotValue> args)
    {
        if(about.Any(expression => expression.Type is ErrorType || failures.Of(expression)) || (scope.Boundary is { } boundary && !boundary.Contains(at)))
        {
            return;
        }

        diagnostics.AdmitOwned(at, DiagnosticFactory.Create(
            descriptor, DiagnosticHelper.ResolveLocation(at), diagnostics.Stage, args, related, analyzerName: analyzerId));
    }

    public void ReportCaused(
        MistDiagnostic descriptor,
        SyntaxNode at,
        IReadOnlyList<Expression> about,
        Diagnostic cause,
        params ReadOnlySpan<SlotValue> args)
    {
        if(about.Any(expression => expression.Type is ErrorType || failures.Of(expression)) || (scope.Boundary is { } boundary && !boundary.Contains(at)))
        {
            return;
        }

        if(cause.Ordinal == 0)
        {
            var withheld = diagnostics.Withhold(() => diagnostics.Add(cause));
            withheld.Discard();
        }

        diagnostics.AdmitOwned(at, DiagnosticFactory.Create(
            descriptor, DiagnosticHelper.ResolveLocation(at), diagnostics.Stage, args, cause: cause.Ordinal, analyzerName: analyzerId));
    }

    public void ReportWrapped(MistDiagnostic descriptor, Finding cause, params ReadOnlySpan<SlotValue> args)
    {
        var admission = DiagnosticFactory.Create(
            cause.Descriptor, DiagnosticHelper.ResolveLocation(cause.At), diagnostics.Stage, cause.Args, analyzerName: analyzerId);
        var withheld = diagnostics.Withhold(() => diagnostics.AdmitOwned(cause.At, admission));
        withheld.Discard();
        foreach(var breach in admission.Breaches)
        {
            diagnostics.Replay(breach);
        }

        ReportCaused(descriptor, cause.At, cause.About, withheld.Occurrences[0], args);
    }

    public bool HasFailure(Expression expression)
    {
        return failures.Of(expression);
    }

    public void Refuse(
        Expression expression,
        MistDiagnostic descriptor,
        IReadOnlyList<Expression> about,
        params ReadOnlySpan<SlotValue> args)
    {
        if(about.Any(value => value.Type is ErrorType || failures.Of(value))
            || (scope.Boundary is { } boundary && !boundary.Contains(expression.Node)))
        {
            return;
        }

        diagnostics.ReportAtNodeTyped(descriptor, expression.Node, analyzerId, args);
        failures.Record(expression);
    }

    public void ResolveFailure(Expression expression)
    {
        if(scope.Boundary is null || scope.Boundary.Contains(expression.Node))
        {
            failures.Resolve(expression, diagnostics);
        }
    }

    public void ReportAtProject(MistDiagnostic descriptor, MistAssembly project, params ReadOnlySpan<SlotValue> args)
    {
        diagnostics.Admit(DiagnosticFactory.Create(
            descriptor, project.ProjectPath is { } path ? new ProjectLocation(path, null) : new Absent(AbsenceReason.Unavailable), diagnostics.Stage,
            args, analyzerName: analyzerId));
    }
}