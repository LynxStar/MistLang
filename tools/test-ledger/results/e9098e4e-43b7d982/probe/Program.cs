using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Driver.Contracts;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;
using Model = Mist.ProgramModel.Model.ProgramModel;

var fixture = typeof(IntrinsicIndexDecisionTests);
var receivers = (string)fixture.GetField("Receivers", BindingFlags.Static | BindingFlags.NonPublic)!.GetRawConstantValue()!;
var types = (string)fixture.GetField("Types", BindingFlags.Static | BindingFlags.NonPublic)!.GetRawConstantValue()!;
var all = StdlibTestHelper.LoadStdlib();
var subset = all.Where(unit => Path.GetFileNameWithoutExtension(unit.Source.Path) is not ("Task" or "Console" or "Math" or "Convert" or "List")).ToImmutableArray();
var rows = new List<object>();
var identityObjects = new HashSet<object>(ReferenceEqualityComparer.Instance);

if(args.Length > 1 && args[1] == "owner")
{
    const string statement = "var e = array[1];";
    _ = StandardModelProbe.Build(receivers + statement, out _, types, standardUnits: all);
    _ = StandardModelProbe.Build(receivers + statement, out _, types, standardUnits: subset);
    var observations = new List<object>();
    foreach(var order in new[] { "AB", "BA", "AB" })
    {
        foreach(var variant in order)
        {
            var units = variant == 'A' ? all : subset;
            var gcBefore = Enumerable.Range(0, 3).Select(GC.CollectionCount).ToArray();
            var allocatedBefore = GC.GetTotalAllocatedBytes(true);
            var threadBefore = GC.GetAllocatedBytesForCurrentThread();
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var model = StandardModelProbe.Build(receivers + statement, out var diagnostics, types, standardUnits: units);
            var ticks = System.Diagnostics.Stopwatch.GetTimestamp() - started;
            var threadBytes = GC.GetAllocatedBytesForCurrentThread() - threadBefore;
            var allocatedBytes = GC.GetTotalAllocatedBytes(true) - allocatedBefore;
            var gcAfter = Enumerable.Range(0, 3).Select(GC.CollectionCount).ToArray();
            Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
            observations.Add(new
            {
                variant = variant.ToString(), order, ticks, frequency = System.Diagnostics.Stopwatch.Frequency,
                allocatedBytes, threadBytes, gcBefore, gcAfter, unitCount = units.Length,
                typeNames = model.TypesByFQN.Keys.Order().ToArray(),
                methodCount = model.TypesByFQN.Values.OfType<MemberType>().Sum(t => t.MethodsList.Count + t.OperatorsList.Count),
            });
            GC.KeepAlive(model);
        }
    }

    File.WriteAllText(args[0], JsonSerializer.Serialize(new { schema = 1, mode = "owner", statement = receivers + statement, types, observations }));
    Console.WriteLine("Owner diagnostic: six fresh builds in AB/BA/AB order; two discarded warmups; no forced GC, no model retention, no whole-suite saving inference.");
    return;
}

foreach(var method in fixture.GetMethods().Where(m => m.GetCustomAttribute<FactAttribute>() is not null))
{
    var inline = method.GetCustomAttributes<InlineDataAttribute>().ToArray();
    var cases = inline.Length == 0 ? new[] { Array.Empty<object>() } : inline.Select(data => data.GetData(method).Single()).ToArray();
    foreach(var arguments in cases)
    {
        var statement = method.Name switch
        {
            "AnIntrinsicElementAccess_RecordsItsDeclaredParameterAndNoIndexer" => (string)arguments[0],
            "AnIndexReachingTheParameterThroughADeclaredImplicit_RecordsTheConversion" => "var e = word[new Counter()];",
            "AFromEndIndexOrARange_RecordsNoSlotAndIsNotJudged" => (string)arguments[0],
            "AnIndexThatReachesInt_IsJudgedOnlyForItsBoundsAtEveryIntrinsicIndexer" => $"{arguments[0]} var a = array[i]; var u = unsized[i]; var s = span[i]; var r = readOnlySpan[i]; var w = word[i]; array[i] = a; span[i] = s;",
            "AConstantThatReachesInt_IsJudgedOnlyForItsBoundsAtEveryIntrinsicIndexer" => $"var a = array[{arguments[0]}]; var u = unsized[{arguments[0]}]; var s = span[{arguments[0]}]; var r = readOnlySpan[{arguments[0]}]; var w = word[{arguments[0]}];",
            _ => throw new InvalidOperationException(method.Name),
        };
        var a = Build(all, statement, out var diagnosticsA);
        var b = Build(subset, statement, out var diagnosticsB);
        var snapshotsA = Snapshot(a);
        var snapshotsB = Snapshot(b);
        Assert.Equal(snapshotsA.Where(kv => snapshotsB.ContainsKey(kv.Key)).ToDictionary(), snapshotsB);
        Assert.Equal(diagnosticsA, diagnosticsB);
        var analysisA = Analyse(a);
        var analysisB = Analyse(b);
        Assert.Equal(analysisA, analysisB);
        rows.Add(new { method = method.Name, arguments, statement, diagnosticsA, diagnosticsB, analysisA, analysisB, snapshotsA, snapshotsB });
    }
}

var controls = new List<object>();
foreach(var statement in new[] { "double i = 1.5; var e = word[i];", "var e = word[\"bad\"];" })
{
    var a = Build(all, statement, out var diagnosticsA);
    var b = Build(subset, statement, out var diagnosticsB);
    var analysisA = Analyse(a);
    var analysisB = Analyse(b);
    Assert.Equal(diagnosticsA, diagnosticsB);
    Assert.Equal(analysisA, analysisB);
    Assert.NotEmpty(diagnosticsA.Concat(analysisA));
    controls.Add(new { kind = "invalid-index", statement, diagnosticsA, diagnosticsB, analysisA, analysisB });
}

foreach(var omitted in new[] { "Array", "Span", "String" })
{
    var reduced = subset.Where(unit => Path.GetFileNameWithoutExtension(unit.Source.Path) != omitted).ToImmutableArray();
    var model = Build(reduced, "var e = array[1]; var s = span[1]; var w = word[1];", out var diagnostics);
    Assert.NotEmpty(diagnostics);
    controls.Add(new { kind = "required-declaration-removed", omitted, diagnostics });
}

File.WriteAllText(args[0], JsonSerializer.Serialize(new { schema = 1, all = all.Select(u => u.Source.Path), subset = subset.Select(u => u.Source.Path), rows, controls, freshIdentityCount = identityObjects.Count }));
Console.WriteLine($"Preservation proof: {rows.Count} original cases, {controls.Count} falsifying controls, {identityObjects.Count} distinct mutable owner identities; all comparisons pass.");

Model Build(ImmutableArray<CompilationUnit> units, string statement, out string[] diagnostics)
{
    var model = StandardModelProbe.Build(receivers + statement, out var built, types, standardUnits: units);
    Assert.True(identityObjects.Add(model));
    Assert.True(identityObjects.Add(model.TypeInterner));
    Assert.True(identityObjects.Add(model.Assemblies.Single(assembly => assembly.Name == "Standard")));
    diagnostics = built.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Number.Value + ":" + d.Message).Order().ToArray();
    return model;
}

static string[] Analyse(Model model)
{
    var diagnostics = new DiagnosticBag();
    ProgramAnalysisRunner.Run(model, diagnostics);
    return diagnostics.ToImmutableArray().Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Number.Value + ":" + d.Message).Order().ToArray();
}

static SortedDictionary<string, string> Snapshot(Model model)
{
    var snapshots = new SortedDictionary<string, string>(StringComparer.Ordinal);
    var diagnostics = new DiagnosticBag();
    var closures = ConstraintClosureMap.Build(model, diagnostics);
    using(IntrinsicSupply.Enter(model, Type.GetType))
    using(AsyncPromotion.Enter(model))
    {
        foreach(var (name, type) in model.TypesByFQN.OrderBy(kv => kv.Key))
        {
            if(type is not MemberType member || !type.Assembly.HasMistSource)
            {
                continue;
            }

            var writer = new CSharpWriter();
            BodyEmitter.ResetTemporaries();
            TypeEmitter.EmitTypeBody(member, closures, model.VariadicUses, writer, diagnostics);
            snapshots.Add(name, writer.ToString());
        }
    }

    Assert.Empty(diagnostics.ToImmutableArray().Where(d => d.Severity == DiagnosticSeverity.Error));
    return snapshots;
}
