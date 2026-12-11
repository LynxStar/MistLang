using System.Diagnostics;
using System.Reflection;
using System.Runtime;
using System.Text.Json;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;

var observe = new Observe();
var first = new Fixture("A");
var second = new Fixture("B");
var inputGraphs = new[] { observe.Graph(first), observe.Graph(second) };
var captures = new List<object>();
var measurements = new List<object>();
var lifetimeChecks = new List<Func<object>>();
IProgramAnalyzer[] rules = [new AccessibilityAnalyzer(), new DeclarationShapeAnalyzer(), new RegexAnalyzer(), new TupleDisciplineAnalyzer(), new DeclarationTierAnalyzer(), new AsyncResultAnalyzer()];
var access = typeof(AccessibilityAnalyzer).GetMethod("CheckPredicate", BindingFlags.NonPublic | BindingFlags.Static)!
    .CreateDelegate<Action<AnalysisContext, Pattern, PredicateSite>>();
var shape = typeof(DeclarationShapeAnalyzer).GetMethod("CheckPredicate", BindingFlags.NonPublic | BindingFlags.Static)!
    .CreateDelegate<Action<AnalysisContext, Pattern?, string, IMistType?, PurityInference>>();
foreach(var fixture in new[] { first, second })
{
    using var graphs = FlowGraphs.Enter(fixture.Model);
    foreach(var (name, scope) in fixture.Scopes)
    {
        var prepared = fixture.Prepare(scope, new DiagnosticBag(), "survey-probe");
        var enumerations = new List<object>();
        var declarations = DeclarationSites.Of(prepared.Context).ToArray();
        var predicates = DeclaredPredicates.Of(prepared.Context).ToArray();
        for(var repetition = 0; repetition < 3; repetition++)
        {
            var context = prepared.Fresh();
            var ds = DeclarationSites.Of(context).ToArray();
            var ps = DeclaredPredicates.Of(context).ToArray();
            if(!declarations.SequenceEqual(ds) || !predicates.SequenceEqual(ps)) { throw new InvalidOperationException("Survey value/order changed within scope"); }
            enumerations.Add(new { repetition, context = observe.Id(context), model = observe.Id(context.Model),
                declarations = ds.Select(s => observe.Site(s, context)).ToArray(), predicates = ps.Select(observe.Predicate).ToArray() });
        }
        lifetimeChecks.Add(() => new { fixture = fixture.Labels.Values.First().Split('/')[0], scope = name,
            declarations = declarations.Select(s => observe.Site(s, prepared.Context)).ToArray(), predicates = predicates.Select(observe.Predicate).ToArray(),
            resurveyDeclarationsEqual = declarations.SequenceEqual(DeclarationSites.Of(prepared.Context)),
            resurveyPredicatesEqual = predicates.SequenceEqual(DeclaredPredicates.Of(prepared.Context)) });
        var judgments = declarations.Select(site => new { site = observe.Site(site, prepared.Context),
            asyncRefused = AsyncResults.Refuses(site, prepared.Context.Model.Clones), tupleRefused = TupleDisciplineAnalyzer.Refuses(site),
            tierFault = DeclarationTiers.Judge(site, prepared.Context.Model.Clones)?.ToString() }).ToArray();
        var ruleRows = new List<object>();
        foreach(var rule in rules)
        {
            for(var repeat = 0; repeat < 2; repeat++)
            {
                var bag = new DiagnosticBag();
                var context = fixture.Prepare(scope, bag, rule.Id).Context;
                rule.Analyze(context);
                ruleRows.Add(new { rule = rule.GetType().Name, repeat, diagnostics = Observe.Diagnostics(bag) });
            }
        }
        captures.Add(new { fixture = fixture.Labels.Values.First().Split('/')[0], scope = name, scopeId = observe.Id(scope),
            types = scope.Types.Select(observe.Type).ToArray(), bodies = scope.Bodies.Select(root => new { root = observe.Id(root.Root), owner = observe.Type(root.Owner), assembly = observe.Id(root.Assembly), member = observe.Id(root.Member) }).ToArray(),
            nodes = prepared.Nodes.Select(observe.Id).ToArray(), extensions = scope.Extensions.Select(observe.Id).ToArray(), scope.RestrictToScope,
            enumerations, judgments, rules = ruleRows,
            retainedDeclarations = declarations.Select(s => observe.Site(s, prepared.Context)).ToArray(), retainedPredicates = predicates.Select(observe.Predicate).ToArray() });
        if(!ReferenceEquals(fixture, first)) { continue; }
        var contextForProducer = prepared.Context;
        measurements.Add(Measure.Run(name, "empty-delegate", () => () => 0));
        measurements.Add(Measure.Run(name, "declarations-stream", () => () => { long count = 0; foreach(var unused in DeclarationSites.Of(contextForProducer)) { count++; } return count; }));
        measurements.Add(Measure.Run(name, "predicates-stream", () => () => { long count = 0; foreach(var unused in DeclaredPredicates.Of(contextForProducer)) { count++; } return count; }));
        measurements.Add(Measure.Run(name, "declarations-materialize", () => () => DeclarationSites.Of(contextForProducer).ToArray().Length));
        measurements.Add(Measure.Run(name, "predicates-materialize", () => () => DeclaredPredicates.Of(contextForProducer).ToArray().Length));
        measurements.Add(Measure.Run(name, "declarations-array", () => () => { long count = 0; foreach(var unused in declarations) { count++; } return count; }));
        measurements.Add(Measure.Run(name, "predicates-array", () => () => { long count = 0; foreach(var unused in predicates) { count++; } return count; }));
        foreach(var rule in rules)
        {
            Func<long> Job(bool judgmentOnly)
            {
                var bag = new DiagnosticBag();
                var context = fixture.Prepare(scope, bag, rule.Id).Context;
                var purity = rule is DeclarationShapeAnalyzer ? new PurityInference(context) : null;
                return () =>
                {
                    long decisions = 0;
                    if(!judgmentOnly) { rule.Analyze(context); }
                    else if(rule is AccessibilityAnalyzer) { foreach(var p in predicates) { access(context, p.Predicate, p.Site); } }
                    else if(rule is DeclarationShapeAnalyzer) { foreach(var p in predicates) { shape(context, p.Predicate, p.Constrained, p.Refines, purity!); } }
                    else if(rule is RegexAnalyzer) { foreach(var p in predicates) { foreach(var regex in BodyWalker.DescendantsAndSelf(p.Predicate).OfType<RegexPattern>()) { _ = RegexSyntax.Error(regex.Pattern); } } }
                    else if(rule is AsyncResultAnalyzer) { foreach(var s in declarations) { if(AsyncResults.Refuses(s, context.Model.Clones)) { decisions++; } } }
                    else if(rule is TupleDisciplineAnalyzer) { foreach(var s in declarations) { if(TupleDisciplineAnalyzer.Refuses(s)) { decisions++; } } }
                    else { foreach(var s in declarations) { if(DeclarationTiers.Judge(s, context.Model.Clones) is not null) { decisions++; } } }
                    return decisions + bag.ToImmutableArray().Length;
                };
            }
            measurements.Add(Measure.Run(name, rule.GetType().Name + "/full", () => Job(false)));
            measurements.Add(Measure.Run(name, rule.GetType().Name + "/decision-loop", () => Job(true)));
        }
        measurements.Add(Measure.Run(name, "context-shell", () => () => { _ = prepared.Fresh(); return 1; }));
        measurements.Add(Measure.Run(name, "scope-prepare", () => () => { _ = fixture.Prepare(scope, new DiagnosticBag(), "survey-probe"); return 1; }));
    }
}
var graphControls = new List<object>();
var ambientGraphs = FlowGraphs.Shared;
object? previousGraph = null;
foreach(var fixture in new[] { first, second })
{
    using(var ownedGraphs = FlowGraphs.Enter(fixture.Model))
    {
        var root = fixture.Whole.Bodies[0].Root;
        var graph = FlowGraphs.Shared.GraphOf(root);
        var again = FlowGraphs.Shared.GraphOf(root);
        if(!ReferenceEquals(graph, again) || ReferenceEquals(previousGraph, graph)) { throw new InvalidOperationException("Graph owner isolation failed"); }
        graphControls.Add(new { model = observe.Id(fixture.Model), root = observe.Id(root), graph = observe.Id(graph),
            repeatedGraph = observe.Id(again), priorModelGraph = observe.Id(previousGraph) });
        previousGraph = graph;
    }
    if(!ReferenceEquals(ambientGraphs, FlowGraphs.Shared)) { throw new InvalidOperationException("Graph scope not disposed"); }
}
var result = new { schema = "mist-survey-ownership-v1", stopwatchFrequency = Stopwatch.Frequency,
    runtime = Environment.Version.ToString(), framework = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
    os = System.Runtime.InteropServices.RuntimeInformation.OSDescription, architecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
    cpuCount = Environment.ProcessorCount, serverGC = GCSettings.IsServerGC, latency = GCSettings.LatencyMode.ToString(),
    graphControls, graphScopeRestored = ReferenceEquals(ambientGraphs, FlowGraphs.Shared), ownerThread = Environment.CurrentManagedThreadId, inputs = inputGraphs, captures, measurements, lifetime = lifetimeChecks.Select(check => check()).ToArray(),
    after = new[] { observe.Graph(first), observe.Graph(second) } };
File.WriteAllText(args[0], JsonSerializer.Serialize(result));
Console.WriteLine($"Survey probe: {captures.Count} scope captures, {measurements.Count} measurement groups; owner thread {Environment.CurrentManagedThreadId}");
