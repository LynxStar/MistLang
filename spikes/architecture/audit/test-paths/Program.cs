using Paths;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Xunit.Abstractions;
using Xunit.Sdk;

var bin = Path.GetFullPath(args[0]);
var scratch = Path.GetFullPath(args[1]);
var tests = Path.Combine(bin, "Mist.Tests.dll");
var core = Path.Combine(AppContext.BaseDirectory, "Mist.Core.dll");
AssemblyLoadContext.Default.Resolving += (context, name) =>
{
    var dll = Path.Combine(AppContext.BaseDirectory, name.Name + ".dll");
    return File.Exists(dll) ? context.LoadFromAssemblyPath(dll) : null;
};
var count = Blocks.Rewrite(Path.Combine(bin, "Mist.Core.dll"), core, Path.Combine(scratch, "blocks.tsv"));
Console.WriteLine($"{count} blocks");
Probe.Hits = new byte[count];
var sources = Blocks.Sources(tests);
var assembly = Assembly.Load("Mist.Tests");
var options = new Options();
if (!options.DisableParallelizationOrDefault() ||
    !((ITestFrameworkExecutionOptions)options).SynchronousMessageReportingOrDefault())
    throw new Exception("Need serial execution with synchronous events");

var diagnostics = new NullMessageSink();
using var discoverer = new XunitTestFrameworkDiscoverer(new ReflectionAssemblyInfo(assembly), new NoSource(), diagnostics);
var discovery = new Discovery();
discoverer.Find(false, discovery, options);
discovery.Done.Wait();
var cases = discovery.Cases;
Console.WriteLine($"{cases.Count} selected methods");
for (int pass = 0; pass <= 2; pass++)
{
    using var output = pass == 0 ? null : File.CreateText(Path.Combine(scratch, $"pass{pass}.jsonl"));
    var sink = new Recording(sources, output);
    using var runner = new XunitTestAssemblyRunner(cases[0].TestMethod.TestClass.TestCollection.TestAssembly,
        cases, diagnostics, sink, options);
    var result = await runner.RunAsync();
    Console.WriteLine($"Pass {pass}: {result.Total} cases, {result.Failed} failed, {result.Skipped} skipped, {result.Time:F1}s");
    if (result.Total != sink.Finished || result.Failed + result.Skipped != 0 || sink.Error)
        throw new Exception("Incomplete pass");
}

sealed class Options : ITestFrameworkDiscoveryOptions, ITestFrameworkExecutionOptions
{
    public TValue GetValue<TValue>(string name)
    {
        if (name.EndsWith("DisableParallelization") || name.EndsWith("SynchronousMessageReporting"))
            return (TValue)(object)true;
        if (name.EndsWith("PreEnumerateTheories"))
            return (TValue)(object)false;
        return default!;
    }

    public void SetValue<TValue>(string name, TValue value) => throw new NotSupportedException();
}

sealed class Discovery : IMessageSink
{
    public readonly ManualResetEventSlim Done = new();
    public readonly List<IXunitTestCase> Cases = [];

    public bool OnMessage(IMessageSinkMessage message)
    {
        if (message is ITestCaseDiscoveryMessage found &&
            found.TestCase.Traits.TryGetValue("Tier", out var tiers) && tiers.Single() is "1" or "2")
            Cases.Add((IXunitTestCase)found.TestCase);
        if (message is IDiscoveryCompleteMessage)
            Done.Set();
        return true;
    }
}

sealed class Recording(Dictionary<int, string> sources, TextWriter? output) : IMessageSink
{
    public int Finished;
    public bool Error;
    ITest? active;

    public bool OnMessage(IMessageSinkMessage message)
    {
        if (message is IFailureInformation failure)
        {
            Console.Error.WriteLine(string.Join("\n", failure.Messages.Concat(failure.StackTraces)));
            Error = true;
        }

        if (message is ITestStarting start)
        {
            if (active != null)
                throw new Exception("Overlapping cases");
            active = start.Test;
            if (output != null)
                Array.Clear(Probe.Hits);
        }

        if (message is ITestFinished end)
        {
            if (active != end.Test)
                throw new Exception("Unpaired test events");
            active = null;
            if (output != null)
            {
                var ids = Probe.Snapshot();
                var test = end.TestCase;
                var method = ((IReflectionMethodInfo)test.TestMethod.Method).MethodInfo;
                var attributes = method.CustomAttributes.Select(a => a.AttributeType.Name).ToArray();
                var kind = attributes.Contains("PropertyAttribute") ? "property" :
                    attributes.Contains("TheoryAttribute") ? "row" : "fact";
                output.WriteLine(JsonSerializer.Serialize(new
                {
                    type = test.TestMethod.TestClass.Class.Name,
                    method = method.Name,
                    display = end.Test.DisplayName,
                    tier = test.Traits["Tier"].Single(),
                    source = sources[method.MetadataToken],
                    kind,
                    ids
                }));
            }

            Finished++;
        }

        return true;
    }
}

sealed class NoSource : ISourceInformationProvider
{
    public ISourceInformation GetSourceInformation(ITestCase testCase) => throw new NotSupportedException();
    public void Dispose() { }
}
