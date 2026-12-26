using System.Collections.Immutable;
using System.Diagnostics;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.ProgramAnalysis;

internal static class ProgramAnalysisRunner
{
    private static readonly InheritanceCycleAnalyzer HierarchyAnalyzer = new();
    private static readonly StructLayoutCycleAnalyzer LayoutAnalyzer = new();
    private static readonly EntryPointAnalyzer ProjectAnalyzer = new();

    private static readonly IProgramAnalyzer[] Analyzers =
    [
        new QualifiedMemberAnalyzer(),
        new AbstractDefaultCallAnalyzer(),
        new OperatorAnalyzer(),
        new FailedExpressionAnalyzer(),
        new ExhaustivenessAnalyzer(),
        new CastAnalyzer(),
        new ResultAnalyzer(),
        new AssignabilityAnalyzer(),
        new StrayRefAnalyzer(),
        new AccessibilityAnalyzer(),
        new DeclarationShapeAnalyzer(),
        new DeclarationPlacementAnalyzer(),
        new ConstraintAnalyzer(),
        new OwnedTypeArgumentAnalyzer(),
        new AnonymousTypeArgumentAnalyzer(),
        new DefaultabilityAnalyzer(),
        new BaseClosingAnalyzer(),
        new UnknownClosureAnalyzer(),
        new StaticThroughRefinementAnalyzer(),
        new ConformanceAnalyzer(),
        new NativeSlotAnalyzer(),
        new PatternAnalyzer(),
        new RegexAnalyzer(),
        new PositionAnalyzer(),
        new FlagReadAnalyzer(),
        new ExchangeAnalyzer(),
        new AccessorAnalyzer(),
        new InitializerAnalyzer(),
        new LoopExitAnalyzer(),
        new DefiniteAssignmentAnalyzer(),
        new StampabilityAnalyzer(),
        new PackedStorageAnalyzer(),
        new PackedEnumAnalyzer(),
        new TupleDisciplineAnalyzer(),
        new OwnershipCheckAnalyzer(),
        new DisciplineAnalyzer(),
        new OwnedFieldTypeAnalyzer(),
        new DeclarationTierAnalyzer(),
        new AsyncResultAnalyzer(),
        new OwnedCompositeAnalyzer(),
        new RefStructPositionAnalyzer(),
        new PatternSuspensionAnalyzer(),
        new ReadonlyAnalyzer(),
        new PurityAnalyzer(),
        new EscapeAnalyzer(),
        new RefinementAnalyzer(),
        new OptionalNarrowingAnalyzer(),
        new ContextAnalyzer(),
    ];

    public static void Run(ProgramModelClass model, DiagnosticBag diagnostics, AnalysisTimings? timings = null, SlotRefinements? refinements = null)
    {
        timings ??= new AnalysisTimings();
        refinements ??= new SlotRefinements();
        using var graphs = FlowGraphs.Enter(model);
        var sourcePaths = SourceTypes.UnitsOf(model).Select(source => source.Unit.SourcePath).ToHashSet(StringComparer.Ordinal);
        var projectStarted = Stopwatch.GetTimestamp();
        ProjectAnalyzer.Analyze(new AnalysisContext(model, new AnalysisScope([], [], [], []), [],
            new Dictionary<object, SourceRoot>(), new Dictionary<object, Expression>(),
            sourcePaths, diagnostics, ProjectAnalyzer.Id, CloneConversionRefusals.None));
        timings.Record(ProjectAnalyzer, Stopwatch.GetElapsedTime(projectStarted));
        var types = SourceTypes.Of(model).ToList();
        var declarations = new AnalysisScope(types, [], [], []);

        // Later consumers follow base types and stored fields to their end, so a model in which either never ends cannot enter them.
        if(refuses(HierarchyAnalyzer, InheritanceCycleAnalyzer.Decide, InheritanceCycleAnalyzer.Report)
            || refuses(LayoutAnalyzer, StructLayoutCycleAnalyzer.Decide, StructLayoutCycleAnalyzer.Report))
        {
            return;
        }

        var bodies = SourceBodies.Of(model).ToList();
        foreach(var body in bodies)
        {
            FlowGraphs.Shared.Register(body.Root);
        }

        FlowGraphs.Shared.PublishConstructors(model, types, bodies.Select(body => body.Root));

        var nodesByRoot = bodies.DistinctBy(body => body.Root, ReferenceEqualityComparer.Instance)
            .ToDictionary(body => body.Root, body => body.ScopedNodes().ToArray(), ReferenceEqualityComparer.Instance);
        var clones = types.OfType<ConcreteType>().Where(IsClone).ToList();
        var conversions = bodies.Where(root => root.Member is CastOperator { ClonesThrough: not null }).ToList();
        var whole = new AnalysisScope(types, bodies, [.. SourceTypes.ExtensionsOf(model)], [])
        {
            DerivedCloneDispatch = new(() => CloneDispatch.OfBodies(bodies, body => nodesByRoot[body.Root], model.ConstructorConstraintClosures.MemberClosings, types.OfType<ConcreteType>())),
        };
        var purity = new PurityInference(whole, model.TypeInterner, model.Clones.IsEmpty ? null : model.Clones);
        var closings = new Lazy<IReadOnlyList<ClosedTypeUse>>(() => ClosingSurvey.Of(model, bodies, sourcePaths));

        var refusals = CloneConversionRefusals.Judge(conversions, root =>
        {
            var findings = new DiagnosticBag(diagnostics.Operation, diagnostics.Stage);
            Analyze(model, new AnalysisScope([], [root], [], [], RestrictToScope: true), whole, nodesByRoot, closings, sourcePaths,
                findings, CloneConversionRefusals.None, timings, AnalysisScopeKind.CloneConversion, refinements, purity);

            return findings.ToImmutableArray();
        });

        var program = new AnalysisScope(
            [.. SourceTypes.Of(model).Where(type => !IsClone(type))],
            [.. bodies.Where(root => !IsClone(root.Owner))],
            [.. SourceTypes.ExtensionsOf(model)],
            model.TypeNamings.Namings);

        if(model.RepeatsTrees)
        {
            var findings = diagnostics.Withhold(analyzeProgram);
            foreach(var finding in findings.Occurrences.DistinctBy(finding => (finding.Number, finding.Location, finding.Message)))
            {
                findings.Replay(finding);
            }

            findings.Discard();
        }
        else
        {
            analyzeProgram();
        }

        void analyzeProgram()
        {
            Analyze(model, program, whole, nodesByRoot, closings, sourcePaths, diagnostics, refusals, timings, AnalysisScopeKind.Program, refinements, purity);
        }

        CloneDiagnostics.Run(
            clones,
            clone => Analyze(
                model,
                new AnalysisScope([clone], [.. bodies.Where(root => root.Owner == clone).Except(conversions)], [], [], RestrictToScope: true),
                whole,
                nodesByRoot,
                closings,
                sourcePaths,
                diagnostics,
                refusals,
                timings,
                AnalysisScopeKind.ClonedType,
                refinements,
                purity),
            diagnostics);

        bool refuses<T>(IProgramAnalyzer analyzer, Func<IEnumerable<MistType>, IReadOnlyList<T>> decide, Action<AnalysisContext, IReadOnlyList<T>> report)
        {
            var started = Stopwatch.GetTimestamp();
            var cycles = decide(types);
            if(cycles.Count > 0)
            {
                report(new AnalysisContext(model, declarations, [],
                    new Dictionary<object, SourceRoot>(), new Dictionary<object, Expression>(),
                    sourcePaths, diagnostics, analyzer.Id, CloneConversionRefusals.None), cycles);
            }

            timings.Record(analyzer, Stopwatch.GetElapsedTime(started));
            return cycles.Count > 0;
        }
    }

    private static void Analyze(
        ProgramModelClass model,
        AnalysisScope scope,
        AnalysisScope whole,
        IReadOnlyDictionary<object, (object Node, Scope? Scope)[]> nodesByRoot,
        Lazy<IReadOnlyList<ClosedTypeUse>> closings,
        IReadOnlySet<string> sourcePaths,
        DiagnosticBag diagnostics,
        IReadOnlyDictionary<CastOperator, ConversionRefusal> refusals,
        AnalysisTimings timings,
        AnalysisScopeKind kind,
        SlotRefinements refinements,
        PurityInference purity)
    {
        timings.RecordScope(kind);

        var nodes = new List<object>();
        var roots = new Dictionary<object, SourceRoot>(ReferenceEqualityComparer.Instance);
        var assignedBy = new Dictionary<object, Expression>(ReferenceEqualityComparer.Instance);

        foreach(var root in scope.Bodies)
        {
            foreach(var (node, _) in nodesByRoot[root.Root])
            {
                nodes.Add(node);
                roots[node] = root;

                if(node is AssignmentExpression assignment)
                {
                    AnalysisContext.RecordAssignment(assignedBy, assignment);
                }
                else if(node is CompoundAssignmentExpression compound)
                {
                    assignedBy[compound.Target] = compound;
                }

                foreach(var written in Exchanges.Written(node))
                {
                    assignedBy[written] = (Expression)node;
                }
            }
        }

        var scopedModel = new AnalysisModel(model, scope, sourcePaths, closings);
        var failures = new ExpressionFailures();

        foreach(var analyzer in Analyzers.Where(analyzer => Runs(analyzer, diagnostics.Operation.Policy)))
        {
            var context = new AnalysisContext(model, scope, nodes, roots, assignedBy, sourcePaths, diagnostics, analyzer.Id, refusals,
                scopedModel, whole, failures, refinements: refinements, purity: purity);
            var started = Stopwatch.GetTimestamp();
            analyzer.Analyze(context);
            timings.Record(analyzer, Stopwatch.GetElapsedTime(started));
        }
    }

    internal static bool Runs(IProgramAnalyzer analyzer, DiagnosticPolicy policy)
    {
        return analyzer.OptionalRule is not { } rule || policy.IsEnabled(rule);
    }

    private static bool IsClone(MistType? type)
    {
        return type is ConcreteType { CloneSource: not null };
    }
}

internal sealed record AnalysisScope(
    IReadOnlyList<MistType> Types,
    IReadOnlyList<SourceRoot> Bodies,
    IReadOnlyList<ExtensionBlock> Extensions,
    IReadOnlyList<TypeNaming> Namings,
    bool RestrictToScope = false)
{
    public Lazy<ImmutableDictionary<ConcreteType, CloneDispatch.Evidence>>? DerivedCloneDispatch { get; init; }

    private readonly Lazy<AnalysisBoundary>? boundary = RestrictToScope
        ? new(() => AnalysisBoundary.Create(Types, Bodies, Extensions, Namings))
        : null;

    public AnalysisBoundary? Boundary => boundary?.Value;

    public bool ContainsBinding(Scope? boundIn)
    {
        if(ConversionScope.Around(boundIn) is { } conversion)
        {
            return Bodies.Any(root => ReferenceEquals(root.Member, conversion));
        }

        for(var current = boundIn; current is not null; current = current.Parent)
        {
            var owner = current switch
            {
                TypeScope type => type.Type,
                CloneScope clone => clone.Clone,
                _ => null,
            };

            if(owner is not null)
            {
                return RestrictToScope
                    ? Types.Contains(owner)
                    : owner is not ConcreteType { CloneSource: not null };
            }

            if(current is ExtensionScope { Block: { } extension })
            {
                return !RestrictToScope || Extensions.Contains(extension);
            }
        }

        return !RestrictToScope;
    }
}