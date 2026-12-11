using System.Collections;
using System.Reflection;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using SyntaxNode = Storm.Runtime.SyntaxNode;

sealed class Observe
{
    private readonly Dictionary<object, int> identities = new(ReferenceEqualityComparer.Instance);
    internal int Id(object? value)
    {
        if(value is null) { return 0; }
        if(!identities.TryGetValue(value, out var id)) { id = identities.Count + 1; identities.Add(value, id); }
        return id;
    }

    internal object At(SyntaxNode? node)
    {
        if(node is null) { return new { id = 0 }; }
        var location = DiagnosticHelper.ResolveLocation(node).Location;
        return new { id = Id(node), kind = node.GetType().Name, spanStart = node.Span.Start, spanLength = node.Span.Length, location };
    }

    internal object Type(IMistType? type)
    {
        return new { id = Id(type), name = type?.FullyQualifiedName, kind = type?.GetType().Name };
    }

    internal object Site(DeclarationSite site, AnalysisContext context)
    {
        return new { id = Id(site), kind = site.Kind.ToString(), site.Name, type = Type(site.Type),
            tier = site.Tier.Tier.ToString(), site.Tier.WritesKeyword, site.Tier.Display, at = At(site.At), site.IsAsync, site.Member,
            inSource = site.At is not null && context.IsInSource(site.At) };
    }

    internal object Predicate(DeclaredPredicate predicate)
    {
        return new { id = Id(predicate), predicate = Id(predicate.Predicate), at = At(predicate.Predicate.Node), predicateKind = predicate.Predicate.GetType().Name,
            predicate.Constrained, refines = Type(predicate.Refines), site = new { id = Id(predicate.Site), owner = Type(predicate.Site.Owner),
                assembly = Id(predicate.Site.Assembly), assemblyName = predicate.Site.Assembly?.Name, reach = predicate.Site.Reach.ToString(), predicate.Site.Kind, predicate.Site.Name } };
    }

    internal static object[] Diagnostics(DiagnosticBag bag)
    {
        return bag.ToImmutableArray().Select(d => (object)new { d.Ordinal, number = d.Number.ToString(), d.Message, severity = d.Severity.ToString(),
            stage = d.Stage.ToString(), d.Location, d.Related, d.Frames, d.AnalyzerName, d.Cause,
            arguments = d.Arguments.Select(a => new { kind = a.GetType().Name, text = a.ToString() }).ToArray() }).ToArray();
    }

    internal object Graph(Fixture fixture)
    {
        var queue = new Queue<object>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        object? Value(object? value)
        {
            if(value is null || value is string || value is bool || value is char || value is decimal) { return value; }
            var type = value.GetType();
            if(type.IsEnum) { return new { enumType = type.FullName, value = value.ToString() }; }
            if(type.IsPrimitive) { return value; }
            if(type.IsValueType)
            {
                return new { valueType = type.FullName, fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .OrderBy(f => f.Name, StringComparer.Ordinal).ToDictionary(f => f.Name, f => Value(f.GetValue(value))) };
            }
            var id = Id(value);
            if(seen.Add(value)) { queue.Enqueue(value); }
            return new { reference = id };
        }
        var model = Value(fixture.Model);
        var scopes = fixture.Scopes.Select(s => new { s.Name, value = Value(s.Scope) }).ToArray();
        var labels = fixture.Labels.Select(pair => new { id = Id(pair.Key), label = pair.Value, value = Value(pair.Key) }).ToArray();
        var rows = new List<object>();
        while(queue.TryDequeue(out var value))
        {
            if(rows.Count > 50000) { throw new InvalidOperationException("Unexpected input graph growth"); }
            var type = value.GetType();
            object fields;
            if(value is Delegate || type.FullName?.StartsWith("System.Lazy`", StringComparison.Ordinal) == true)
            {
                fields = new { excluded = "Unevaluated execution/lazy state; construction and owner are in probe source" };
            }
            else if(value is IDictionary dictionary)
            {
                var entries = new List<object>();
                foreach(DictionaryEntry entry in dictionary) { entries.Add(new { key = Value(entry.Key), value = Value(entry.Value) }); }
                fields = entries;
            }
            else if(value is IEnumerable sequence)
            {
                fields = sequence.Cast<object?>().Select(Value).ToArray();
            }
            else
            {
                var members = new SortedDictionary<string, object?>(StringComparer.Ordinal);
                for(var current = type; current is not null && current != typeof(object); current = current.BaseType)
                {
                    foreach(var field in current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).OrderBy(f => f.Name, StringComparer.Ordinal))
                    {
                        members.Add(current.Name + "." + field.Name, Value(field.GetValue(value)));
                    }
                }
                fields = members;
            }
            rows.Add(new { id = Id(value), type = type.FullName, fields });
        }
        return new { model, scopes, labels, rows };
    }
}
