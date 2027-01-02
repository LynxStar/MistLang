using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// Whether each call of a body is answered by the most specific extension blocks. Every trial and binding around a
/// call meets it again, so a call nested n deep would be tried 2^n times if each meeting asked again. The answer is
/// kept under everything around the call that a trial can change, since a lambda tried under several parameter types
/// can have the calls inside it answered differently under each. A local the call does not name is left out, since
/// keying on it would only have the same question asked again. The scope that holds a local is left out too, since a
/// trial binds in a scope of its own what the binding after it puts in the enclosing one.
/// </summary>
internal sealed class ExtensionReadings
{
    private readonly ExtensionDecisionCache answers = new();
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
        return answers.Known(call.Key);
    }

    public void Made(Meeting call, bool answered)
    {
        answers.Made(call.Key, answered);
    }

    internal readonly struct Meeting : IEquatable<Meeting>
    {
        internal ExtensionMeeting Key { get; }

        public Meeting(SyntaxNode call, MethodGroupExpression group, IReadOnlySet<string>? names, BindingContext ctx)
        {
            Key = ExtensionReuse.At(new Environment(call, group, ctx), names);
        }

        public Meeting(IReadOnlyList<object?> met)
        {
            Key = new ExtensionMeeting(met.Select(PartOf).ToArray());
        }

        public static IReadOnlySet<string>? Words(SyntaxNode written)
        {
            return ExtensionWords.Of(written.Origin is ParsedOrigin { Source: var source }
                ? source.Contents.Substring(written.Span.Start, written.Span.Length) : null);
        }

        public static IEnumerable<LocalVariable> Visible(IReadOnlySet<string>? names, Scope? from)
        {
            return ExtensionReuse.Visible(names, Outward(from)).Select(item => ((LocalView)item).Local);
        }

        public bool Equals(Meeting other)
        {
            return Key.Equals(other.Key);
        }

        public override bool Equals(object? obj)
        {
            return obj is Meeting other && Equals(other);
        }

        public override int GetHashCode()
        {
            return Key.GetHashCode();
        }
    }

    private static IExtensionPart Absent { get; } = new Part(null);
    private static IExtensionPart Yes { get; } = new Part(true);
    private static IExtensionPart No { get; } = new Part(false);

    internal static IExtensionPart PartOf(object? value)
    {
        return value is null ? Absent : value is bool flag ? PartOf(flag) : new Part(value);
    }

    private static IExtensionPart PartOf(bool value)
    {
        return value ? Yes : No;
    }

    private sealed class Part(object? value) : IExtensionPart
    {
        private readonly object? value = value;

        public int Hash => value?.GetHashCode() ?? 0;

        public bool Same(IExtensionPart other)
        {
            return other is Part part && Equals(value, part.value);
        }
    }

    private static IEnumerable<IExtensionLocal> Outward(Scope? from)
    {
        if(from is null)
        {
            yield break;
        }

        for(var scope = from; scope is not null; scope = scope.Parent)
        {
            if(scope is BodyScope body)
            {
                foreach(var local in body.Locals.Values)
                {
                    yield return new LocalView(local, from);
                }
            }
        }
    }

    private sealed class LocalView(LocalVariable local, Scope from) : IExtensionLocal
    {
        public LocalVariable Local => local;
        public string Name => local.Name;
        public IExtensionPart Named => PartOf(local.Name);
        public IExtensionPart Type => PartOf(local.Type);
        public IExtensionPart Narrowed => PartOf(BodyScope.NarrowedIn(from, local));
    }

    private sealed class Environment(SyntaxNode call, MethodGroupExpression group, BindingContext ctx) : IExtensionEnvironment
    {
        public IExtensionPart Syntax => PartOf(call);
        public IExtensionPart MemberName => PartOf(group.MemberName);
        public IExtensionPart TargetType => PartOf(ctx.TargetType);
        public IExtensionPart TargetFailed => PartOf(ctx.TargetTypeIsFailed);
        public IExtensionPart ReturnType => PartOf(ctx.ReturnType);
        public IExtensionPart ReturnFailed => PartOf(ctx.ReturnTypeIsFailed);
        public IExtensionPart IsOperand => PartOf(ctx.IsOperand);
        public IExtensionPart IsAsync => PartOf(ctx.IsAsyncContext);
        public IExtensionPart InLambda => PartOf(ctx.InLambda);
        public IExtensionPart Settled => PartOf(ctx.SettledMethodGroup);
        public IExtensionPart FlagsWithheld => PartOf(ctx.Flags.IsWithheld);
        public IExtensionPart FlagsSecondChoice => PartOf(ctx.Flags.IsSecondChoice);
        public IExtensionPart EnumsWithheld => PartOf(ctx.Enums.IsWithheld);
        public IEnumerable<IExtensionLocal> Outward => ExtensionReadings.Outward(ctx.Scope);
    }
}