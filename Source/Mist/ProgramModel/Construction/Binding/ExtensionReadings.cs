using System.Text.RegularExpressions;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// Whether each call of a body is answered by the most specific extension blocks. A call is met again by every
/// trial and binding around it, and a call nested n deep would be tried 2^n times if each meeting asked again. The
/// answer is kept under everything around the call that a trial can change, since a lambda tried under several
/// parameter types can have the calls inside it answered differently under each, but only for the locals whose names
/// the call's text holds: one it cannot mention would only have the same question asked again. Which scope holds
/// a local is left out, since a trial binds in a scope of its own what the binding after it puts in the enclosing one.
/// </summary>
internal sealed class ExtensionReadings
{
    private readonly Dictionary<Meeting, bool> answers = [];
    private readonly Dictionary<SyntaxNode, IReadOnlySet<string>?> named = new(ReferenceEqualityComparer.Instance);

    public Meeting At(SyntaxNode call, MethodGroupExpression group, BindingContext ctx)
    {
        if(!named.TryGetValue(call, out var names))
        {
            names = call.Parent is PostfixNode whole ? Meeting.Words(whole) : null;
            named.Add(call, names);
        }

        return new Meeting(call, group, names, ctx);
    }

    public bool? Known(Meeting call)
    {
        return answers.TryGetValue(call, out var answered) ? answered : null;
    }

    public void Made(Meeting call, bool answered)
    {
        answers[call] = answered;
    }

    internal readonly struct Meeting : IEquatable<Meeting>
    {
        private readonly object?[] around;
        private readonly int hash;

        public Meeting(SyntaxNode call, MethodGroupExpression group, IReadOnlySet<string>? names, BindingContext ctx)
        {
            List<object?> met =
            [
                call, group.MemberName, ctx.TargetType, ctx.TargetTypeIsFailed, ctx.ReturnType, ctx.ReturnTypeIsFailed,
                ctx.IsOperand, ctx.IsAsyncContext, ctx.InLambda, ctx.SettledMethodGroup, ctx.Flags.IsWithheld, ctx.Flags.IsSecondChoice, ctx.Enums.IsWithheld,
            ];

            foreach(var local in Visible(names, ctx.Scope))
            {
                met.Add(local.Name);
                met.Add(local.Type);
                met.Add(BodyScope.NarrowedIn(ctx.Scope, local));
            }

            this = new Meeting(met);
        }

        public Meeting(IReadOnlyList<object?> met)
        {
            around = [.. met];
            var combined = new HashCode();

            foreach(var part in around)
            {
                combined.Add(part);
            }

            hash = combined.ToHashCode();
        }

        public static IReadOnlySet<string>? Words(SyntaxNode written)
        {
            return written.Origin is ParsedOrigin { Source: var source }
                ? Regex.Matches(source.Contents.Substring(written.Span.Start, written.Span.Length), @"\w+").Select(word => word.Value).ToHashSet(StringComparer.Ordinal)
                : null;
        }

        public static IEnumerable<LocalVariable> Visible(IReadOnlySet<string>? names, Scope? from)
        {
            var visible = new SortedDictionary<string, LocalVariable>(StringComparer.Ordinal);

            for(var scope = from; scope is not null; scope = scope.Parent)
            {
                if(scope is BodyScope body)
                {
                    foreach(var local in body.Locals.Values.Where(local => names?.Contains(local.Name) != false))
                    {
                        _ = visible.TryAdd(local.Name, local);
                    }
                }
            }

            return visible.Values;
        }

        public bool Equals(Meeting other)
        {
            return hash == other.hash && around.AsSpan().SequenceEqual(other.around);
        }

        public override bool Equals(object? obj)
        {
            return obj is Meeting other && Equals(other);
        }

        public override int GetHashCode()
        {
            return hash;
        }
    }
}