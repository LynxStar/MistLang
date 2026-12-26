using System.Diagnostics;
using Mist.Common.Source;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist;

internal sealed class EmissionProfile : IDisposable
{
    private readonly EmissionProfile? enclosing = Current;
    private readonly Dictionary<string, (int Calls, long Ticks)> timings = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<object, int>> counters = new(StringComparer.Ordinal);
    private readonly Dictionary<object, int> identities = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, GenericDeclaration> generics = new(ReferenceEqualityComparer.Instance);
    private bool printingBody;
    private (int Files, long Lines, long Bytes) size;
    private (long Lines, long Bytes)? projectSize;

    [field: ThreadStatic]
    public static EmissionProfile? Current { get; private set; }

    public static EmissionProfile? Start()
    {
        if(Environment.GetEnvironmentVariable("MIST_SPIKE_PROFILE") != "1")
        {
            return null;
        }

        return Current = new EmissionProfile();
    }

    public static Timer Time(string name)
    {
        return Current is { } profile ? new Timer(profile, name, Stopwatch.GetTimestamp()) : default;
    }

    public static T Measure<T>(string name, Func<T> action)
    {
        using var timer = Time(name);
        return action();
    }

    public static void Measure(string name, Action action)
    {
        using var timer = Time(name);
        action();
    }

    public static Timer Body()
    {
        if(Current is not { printingBody: false } profile)
        {
            return default;
        }

        profile.printingBody = true;
        return new Timer(profile, "Body printing", Stopwatch.GetTimestamp(), IsBody: true);
    }

    public void Count(string name, object input)
    {
        if(!counters.TryGetValue(name, out var inputs))
        {
            inputs = name is "LocalLifetimes.Plan" or "FlowGraphBuilder.Build" or "TypeNameEmitter.Emit" or "StructFlattener.Flatten"
                ? new Dictionary<object, int>(ReferenceEqualityComparer.Instance) : [];
            counters.Add(name, inputs);
        }

        inputs[input] = inputs.GetValueOrDefault(input) + 1;
    }

    public string Ordered(IEnumerable<object> inputs)
    {
        return string.Join(",", inputs.Select(Id));
    }

    public string Unordered(IEnumerable<object> inputs)
    {
        return string.Join(",", inputs.Select(Id).Order());
    }

    public void Program(string name, TypeInterner interner, string requests = "")
    {
        Count(name, $"{Id(interner)}/{interner.ConstructedTypes.Count}/{interner.UnionTypes.Count}/{interner.LiftedTypes.Count}/{requests}");
    }

    public void Generic(object declaration, string name, string kind, string form, string closing)
    {
        if(!generics.TryGetValue(declaration, out var item))
        {
            item = new GenericDeclaration(name, kind);
            generics.Add(declaration, item);
        }

        _ = item.Forms.Add((form, closing));
    }

    public void Sources(IReadOnlyList<string> paths, string projectPath)
    {
        foreach(var path in paths)
        {
            size.Bytes += new FileInfo(path).Length;
            size.Lines += File.ReadLines(path).LongCount();
        }

        size.Files = paths.Count;
        projectSize = (File.ReadLines(projectPath).LongCount(), new FileInfo(projectPath).Length);
    }

    public void Dispose()
    {
        Current = enclosing;
        foreach(var (name, (calls, ticks)) in timings)
        {
            Console.Error.WriteLine(FormattableString.Invariant($"MIST_PROFILE\ttime\t{name}\t{calls}\t{Stopwatch.GetElapsedTime(0, ticks).TotalMilliseconds:F6}"));
        }

        foreach(var (name, inputs) in counters)
        {
            Console.Error.WriteLine(FormattableString.Invariant($"MIST_PROFILE\tcount\t{name}\t{inputs.Values.Sum()}\t{inputs.Count}"));
            if(name is "LocalLifetimes.Plan" or "FlowGraphBuilder.Build")
            {
                foreach(var (root, calls) in inputs)
                {
                    Console.Error.WriteLine(FormattableString.Invariant($"MIST_PROFILE\tbody\t{name}\t{Id(root)}\t{calls}\t{LocationOf(root)}"));
                }
            }
        }

        foreach(var declaration in generics.Values)
        {
            foreach(var group in declaration.Forms.GroupBy(item => item.Form, StringComparer.Ordinal))
            {
                Console.Error.WriteLine(FormattableString.Invariant($"MIST_PROFILE\tgeneric\t{declaration.Kind}\t{group.Key}\t{group.Count()}\t{declaration.Name}"));
            }
        }

        Console.Error.WriteLine(FormattableString.Invariant($"MIST_PROFILE\tsize\t{size.Files}\t{size.Lines}\t{size.Bytes}"));
        if(projectSize is { } project)
        {
            Console.Error.WriteLine(FormattableString.Invariant($"MIST_PROFILE\tproject\t1\t{project.Lines}\t{project.Bytes}"));
        }
    }

    private int Id(object input)
    {
        if(!identities.TryGetValue(input, out var id))
        {
            id = identities.Count + 1;
            identities.Add(input, id);
        }

        return id;
    }

    private static string LocationOf(object root)
    {
        var node = root switch
        {
            Block block => block.Node,
            Expression expression => expression.Node,
            _ => null,
        };
        return node?.Origin is ParsedOrigin text
            ? $"{text.Source.Path}:{node.Span.Start}" : root.GetType().Name;
    }

    internal readonly record struct Timer(EmissionProfile Profile, string Name, long Start, bool IsBody = false) : IDisposable
    {
        public void Dispose()
        {
            if(Profile is null)
            {
                return;
            }

            var (calls, ticks) = Profile.timings.GetValueOrDefault(Name);
            Profile.timings[Name] = (calls + 1, ticks + Stopwatch.GetTimestamp() - Start);
            if(IsBody)
            {
                Profile.printingBody = false;
            }
        }
    }

    private sealed record GenericDeclaration(string Name, string Kind)
    {
        public HashSet<(string Form, string Closing)> Forms { get; } = [];
    }
}