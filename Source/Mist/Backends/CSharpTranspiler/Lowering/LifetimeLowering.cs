using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A guarded local's flag changes inside the expression, for the reason <see cref="LifetimePlan"/> gives.
/// </summary>
internal static class LifetimeLowering
{
    [ThreadStatic]
    private static LifetimePlan? active;

    [ThreadStatic]
    private static Dictionary<object, string>? flags;

    [ThreadStatic]
    private static bool used;

    [ThreadStatic]
    private static Dictionary<Expression, (string Temp, string Flag)>? lent;

    [ThreadStatic]
    private static HashSet<Statement>? lending;

    [ThreadStatic]
    private static Dictionary<Expression, string>? located;

    [ThreadStatic]
    private static Dictionary<object, string>? receivers;

    [ThreadStatic]
    private static Dictionary<Block, List<(string Temp, string Flag, IMistType Type)>>? renewed;

    [ThreadStatic]
    private static HashSet<Statement>? ending;

    [ThreadStatic]
    private static HashSet<LocalVariable>? released;

    [ThreadStatic]
    private static Dictionary<LocalVariable, string>? bindings;

    public static LifetimePlan Active => active ?? LifetimePlan.Empty;

    public static void Reset()
    {
        used = false;
    }

    public static bool Used()
    {
        return used;
    }

    public static Body? Enter(Block body, Method? method = null, ConcreteType? holder = null)
    {
        return Enter((object)body, method, holder);
    }

    public static Body? Enter(Expression value)
    {
        return Enter(value, method: null, holder: null);
    }

    private static Body? Enter(object root, Method? method, ConcreteType? holder)
    {
        if(active is not null)
        {
            return null;
        }

        active = LocalLifetimes.Plan(root, method, holder);
        flags = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
        lent = new Dictionary<Expression, (string, string)>(ReferenceEqualityComparer.Instance);
        lending = new HashSet<Statement>(ReferenceEqualityComparer.Instance);
        located = new Dictionary<Expression, string>(ReferenceEqualityComparer.Instance);
        renewed = new Dictionary<Block, List<(string, string, IMistType)>>(ReferenceEqualityComparer.Instance);
        ending = new HashSet<Statement>(ReferenceEqualityComparer.Instance);
        receivers = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
        released = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
        bindings = new Dictionary<LocalVariable, string>(ReferenceEqualityComparer.Instance);
        return new Body();
    }

    /// <summary>
    /// The temporaries holding what a statement lends -- see <see cref="LentValues"/> -- declared ahead of
    /// it and empty until the value is made, so a release finds nothing to drop on a path that never made
    /// it. Each statement is lent for once; the second visit is the emission of its own body.
    /// </summary>
    public static List<(string Temp, string Flag, IMistType Type)> Lend(Statement statement, CSharpWriter writer)
    {
        if(lent is null || lending is null || renewed is null || !lending.Add(statement))
        {
            return [];
        }

        var held = LentValues.Once(statement, Active.Ownership, Active.Taken.ContainsKey).Select(value => Hold(value, writer)).ToList();
        var repeated = LentValues.Repeated(statement, Active.Taken.ContainsKey).Select(value => Hold(value, writer)).ToList();
        Locate(LentValues.Located(statement), writer);
        var retaken = Owners(LentValues.RepeatedNodes(statement), writer).ToList();
        held.AddRange(Owners(LentValues.Nodes(statement), writer));
        repeated.AddRange(retaken);

        if(repeated.Count > 0)
        {
            renewed[BodyOf(statement)] = repeated;
            if(LentValues.RepeatsBinding(statement))
            {
                _ = ending!.Add(statement);
            }
        }

        return [.. held, .. repeated];
    }

    public static List<(string Temp, string Flag, IMistType Type)> Lend(Expression root, CSharpWriter writer, bool discarded = false)
    {
        if(lent is null)
        {
            return [];
        }

        Locate(LentValues.Located([root]), writer);
        List<(string Temp, string Flag, IMistType Type)> held = [.. LentValues.Within(root, discarded, Active.Taken.ContainsKey).Select(value => Hold(value, writer))];
        held.AddRange(Owners(LentValues.Nodes([root]), writer));
        return held;
    }

    /// <summary>
    /// The flags of the pattern variables a statement's expressions hand a value to (<see cref="LifetimePlan.Bound"/>): an
    /// arm's, declared ahead of the statement so the arm can take the value and release it, and one a test takes as it
    /// matches or before its region is entered, whose value the statement holds in a temporary that every later use names
    /// and releases as its own, since the C# pattern variable is out of reach there.
    /// </summary>
    private static IEnumerable<(string Temp, string Flag, IMistType Type)> Owners(IEnumerable<object> nodes, CSharpWriter writer)
    {
        foreach(var node in nodes.Where(node => node is SwitchArm or IsPatternExpression))
        {
            var entering = Active.Bound.GetValueOrDefault(node) ?? [];
            var hoisted = node is IsPatternExpression test ? PatternBindings.Sites([test]).Select(site => site.Binding).Where(Hoists) : [];
            foreach(var binding in entering.Concat(hoisted).Where(binding => flags?.ContainsKey(binding) == false))
            {
                used = true;
                var flag = BodyEmitter.TemporaryName();
                writer.WriteLine($"var {flag} = false;");
                flags![binding] = flag;

                if(node is IsPatternExpression)
                {
                    var temp = BodyEmitter.TemporaryName();
                    writer.WriteLine($"{TypeNameEmitter.EmitInferable(binding.Type)} {temp} = default!;");
                    bindings![binding] = temp;
                    yield return (temp, flag, binding.Type);
                }
            }
        }
    }

    private static bool Hoists(LocalVariable binding)
    {
        return Active.HandOffs.Values.Contains(binding) && !Active.Bound.Any(pair => pair.Key is SwitchArm && pair.Value.Contains(binding));
    }

    public static string HandingRef(string name, string? to, string? from)
    {
        used = true;
        return (to, from) switch
        {
            ({ } owner, { } holder) => $"MistOwnership.HandingRef(ref {name}, ref {owner}, ref {holder})",
            ({ } owner, null) => $"MistOwnership.HandingRef(ref {name}, ref {owner}, true)",
            (null, { } holder) => $"MistOwnership.HandingRef(ref {name}, ref {holder}, false)",
            _ => name,
        };
    }

    public static string? HeldAs(LocalVariable binding)
    {
        return bindings?.GetValueOrDefault(binding);
    }

    public static string Handing(string? to, string? from)
    {
        used = true;
        return (to, from) switch
        {
            ({ } owner, { } holder) => $"MistOwnership.Handing(ref {owner}, ref {holder})",
            ({ } owner, null) => $"MistOwnership.Taken(true, ref {owner})",
            (null, { } holder) => $"MistOwnership.Handed(true, ref {holder})",
            _ => "true",
        };
    }

    private static void Locate(IEnumerable<Expression> values, CSharpWriter writer)
    {
        foreach(var value in values.Where(value => located?.ContainsKey(value) == false))
        {
            used = true;
            var temp = BodyEmitter.TemporaryName();
            writer.WriteLine($"{TypeNameEmitter.EmitInferable(value.Type)} {temp} = default!;");
            located![value] = temp;
        }
    }

    public static string LendCopy()
    {
        used = true;
        return "MistOwnership.LendCopy(";
    }

    public static string Release(string value)
    {
        used = true;
        return $"MistOwnership.Released({value})";
    }

    public static string? LocatedAt(Expression value)
    {
        used = true;
        return located?.GetValueOrDefault(value);
    }

    private static (string Temp, string Flag, IMistType Type) Hold(Expression value, CSharpWriter writer)
    {
        used = true;
        var temp = BodyEmitter.TemporaryName();
        var flag = BodyEmitter.TemporaryName();
        writer.WriteLine($"{TypeNameEmitter.EmitInferable(value.Type)} {temp} = default!;");
        writer.WriteLine($"var {flag} = false;");
        lent![value] = (temp, flag);
        flags![value] = flag;
        return (temp, flag, value.Type);
    }

    public static (string Temp, string Flag)? LentAt(Expression value)
    {
        return lent is not null && lent.TryGetValue(value, out var held) ? held : null;
    }

    public static IReadOnlyList<(string Temp, string Flag, IMistType Type)> Renewed(Block body)
    {
        return renewed?.GetValueOrDefault(body) is { } found && !(ending?.Any(loop => ReferenceEquals(BodyOf(loop), body)) ?? false) ? found : [];
    }

    public static IReadOnlyList<(string Temp, string Flag, IMistType Type)> Renewed(Statement loop)
    {
        return ending?.Contains(loop) == true && renewed?.GetValueOrDefault(BodyOf(loop)) is { } found ? found : [];
    }

    private static Block BodyOf(Statement loop)
    {
        return loop is WhileStatement whileLoop ? whileLoop.Body : ((ForStatement)loop).Body;
    }

    public static LifetimeRelease ReleaseOf(LocalDeclarationStatement declaration, IReadOnlyList<Statement> remainder)
    {
        return DropInsertion.ReleaseOf(declaration, remainder, Active);
    }

    public static LifetimeRelease ReleaseOf(LocalVariable target, IReadOnlyList<Statement> remainder)
    {
        var release = DropInsertion.ReleaseOf(target, remainder, Active);

        if(released is not null && release is LifetimeRelease.AtExit && !Active.Covers(target))
        {
            _ = released.Add(target);
        }

        return release;
    }

    public static string? Declare(
        LocalDeclarationStatement declaration, LifetimeRelease release, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var local = declaration.Local;

        if(release is not LifetimeRelease.Guarded || flags is null)
        {
            BodyEmitter.EmitStatement(declaration, writer, diagnostics);
            return null;
        }

        if(declaration.Initializer is null)
        {
            writer.WriteLine($"{TypeNameEmitter.EmitInferable(local.Type)} {LocalNames.Of(local)} = default!;");
        }
        else
        {
            BodyEmitter.EmitStatement(declaration, writer, diagnostics);
        }

        return Flag(local, declaration.Initializer is not null, writer);
    }

    public static string? Flag(object owner, bool owned, CSharpWriter writer)
    {
        if(flags is null || !Active.NeedsFlag(owner))
        {
            return null;
        }

        used = true;
        var flag = BodyEmitter.TemporaryName();
        flags[owner] = flag;
        writer.WriteLine($"var {flag} = {(owned ? "true" : "false")};");
        return flag;
    }

    public static string? FlagOf(object owner)
    {
        return flags?.GetValueOrDefault(owner);
    }

    public static void ReleasedAtExit(LocalDeclarationStatement declaration, LifetimeRelease release)
    {
        if(released is not null && release is LifetimeRelease.AtExit && !Active.Covers(declaration))
        {
            _ = released.Add(declaration.Local);
        }
    }

    public static bool IsReleasedAtExit(LocalVariable local)
    {
        return released?.Contains(local) == true;
    }

    public static string? Replacing(object? owner)
    {
        used = true;
        return owner is null ? null : FlagOf(owner);
    }

    public static IDisposable? EnterScope(WithBlockStatement scope, CSharpWriter writer)
    {
        if(Active.ReleaseAt(scope) is not var (owner, _) || FlagOf(owner) is not null || !Active.NeedsFlag(owner))
        {
            return null;
        }

        _ = Flag(owner, owned: true, writer);
        return new ScopeFlag(owner);
    }

    public static IReadOnlyList<(string Flag, bool Owned, string? Receiver)> MarksAfter(Expression node)
    {
        if(active is null || flags is null || active.MarksAfter(node) is not { Count: > 0 } planned)
        {
            return [];
        }

        var marks = new List<(string, bool, string?)>();

        foreach(var mark in planned)
        {
            if(flags.TryGetValue(mark.Owner, out var flag))
            {
                marks.Add((flag, mark.Owned, mark.Gate is { } gate ? receivers?.GetValueOrDefault(gate) : null));
            }
        }

        return marks;
    }

    public static void Capture(InvocationExpression call)
    {
        if(receivers is not null && call.Receiver is MemberAccessExpression access && Active.Gates(call))
        {
            used = true;
            var name = BodyEmitter.TemporaryName();
            receivers[call] = name;
            receivers[access.Receiver] = name;
        }
    }

    public static string? Captured(Expression receiver)
    {
        return receivers is not null && receivers.Remove(receiver, out var name) ? name : null;
    }

    public static void Open(IReadOnlyList<(string Flag, bool Owned, string? Receiver)> marks, CSharpWriter writer)
    {
        foreach(var (_, owned, receiver) in marks)
        {
            writer.Append(owned ? "MistOwnership.Taken(" : receiver is null ? "MistOwnership.Handed(" : $"MistOwnership.HandedTo({receiver}, ");
        }
    }

    public static void Set(IReadOnlyList<(string Flag, bool Owned, string? Receiver)> marks, CSharpWriter writer)
    {
        foreach(var (flag, owned, _) in marks)
        {
            writer.Append($"; {flag} = {(owned ? "true" : "false")}");
        }
    }

    public static void Close(IReadOnlyList<(string Flag, bool Owned, string? Receiver)> marks, CSharpWriter writer)
    {
        for(var i = marks.Count - 1; i >= 0; i--)
        {
            writer.Append($", ref {marks[i].Flag})");
        }
    }

    public static void Emit(CSharpWriter writer)
    {
        writer.WriteLine("[System.Runtime.CompilerServices.CompilerGenerated]");
        writer.WriteLine("internal static class MistOwnership");

        using(writer.Block())
        {
            writer.WriteLine("public static T Handed<T>(T value, scoped ref bool owned) where T : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("owned = false;");
                writer.WriteLine("return value;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static T Taken<T>(T value, scoped ref bool owned) where T : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("owned = true;");
                writer.WriteLine("return value;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static T HandedTo<TReceiver, T>(TReceiver receiver, T value, scoped ref bool owned) where T : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("if (receiver is not null)");
                using(writer.Block())
                {
                    writer.WriteLine("owned = false;");
                }

                writer.WriteLine("return value;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static T Replaced<T>(ref T slot, T value, ref bool owned, System.Action<T> release)");
            using(writer.Block())
            {
                writer.WriteLine("var old = slot;");
                writer.WriteLine("var held = owned;");
                writer.WriteLine("slot = value;");
                writer.WriteLine("owned = true;");
                writer.WriteLine("if (held)");
                using(writer.Block())
                {
                    writer.WriteLine("release(old);");
                }

                writer.WriteLine("return value;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static T Replaced<T>(ref T slot, T value, System.Action<T> release)");
            using(writer.Block())
            {
                writer.WriteLine("var old = slot;");
                writer.WriteLine("slot = value;");
                writer.WriteLine("if (old is not null)");
                using(writer.Block())
                {
                    writer.WriteLine("release(old);");
                }

                writer.WriteLine("return value;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static void Released<T>(T value)");
            using(writer.Block())
            {
                writer.WriteLine("var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;");
                writer.WriteLine("if (value is not null && value.GetType().GetMethod(\"Drop\", flags, System.Type.EmptyTypes) is { } drop)");
                using(writer.Block())
                {
                    writer.WriteLine("_ = drop.Invoke(value, System.Reflection.BindingFlags.DoNotWrapExceptions, null, null, null);");
                }
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static T Ended<T>(T value, System.Action<T> release)");
            using(writer.Block())
            {
                writer.WriteLine("release(value);");
                writer.WriteLine("return value;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public delegate void Entry<TTarget, TValue>(ref TTarget target, TValue value);");
            writer.WriteBlankLine();
            writer.WriteLine("public static TTarget Initialized<TTarget, TValue>(TTarget target, TValue value, Entry<TTarget, TValue> entry)");
            using(writer.Block())
            {
                writer.WriteLine("entry(ref target, value);");
                writer.WriteLine("return target;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static ref T Lent<T>(ref T slot, T value, scoped ref bool owned) where T : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("slot = value;");
                writer.WriteLine("owned = true;");
                writer.WriteLine("return ref slot;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static ref T Lent<T>(ref T slot, T value) where T : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("slot = value;");
                writer.WriteLine("return ref slot;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static T LendCopy<T>(T value)");
            using(writer.Block())
            {
                writer.WriteLine("if (value is null || !typeof(T).IsValueType)");
                using(writer.Block())
                {
                    writer.WriteLine("return value;");
                }

                writer.WriteLine($"var copy = typeof(T).GetMethod(\"{StructCopyEmitter.MethodName}\", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance, System.Type.EmptyTypes);");
                writer.WriteLine("return copy is null ? value : (T)copy.Invoke(value, null)!;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static bool Handing(scoped ref bool to, scoped ref bool from)");
            using(writer.Block())
            {
                writer.WriteLine("to |= from;");
                writer.WriteLine("from = false;");
                writer.WriteLine("return true;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static ref T HandingRef<T>(ref T slot, scoped ref bool to, scoped ref bool from) where T : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("to |= from;");
                writer.WriteLine("from = false;");
                writer.WriteLine("return ref slot;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static ref T HandingRef<T>(ref T slot, scoped ref bool flag, bool owned) where T : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("flag = owned;");
                writer.WriteLine("return ref slot;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static bool Bound<T>(T value, out T slot)");
            using(writer.Block())
            {
                writer.WriteLine("slot = value;");
                writer.WriteLine("return true;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public delegate void Release<TValue>(TValue value) where TValue : allows ref struct;");
            writer.WriteBlankLine();
            writer.WriteLine("public static bool Kept<TValue>(bool guard, TValue value, ref bool owned, Release<TValue> release) where TValue : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("if (!guard && owned)");
                using(writer.Block())
                {
                    writer.WriteLine("owned = false;");
                    writer.WriteLine("release(value);");
                }

                writer.WriteLine("return guard;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static TResult Ending<TResult, TValue>(TResult result, TValue value, ref bool owned, Release<TValue> release) where TResult : allows ref struct where TValue : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("if (owned)");
                using(writer.Block())
                {
                    writer.WriteLine("owned = false;");
                    writer.WriteLine("release(value);");
                }

                writer.WriteLine("return result;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static T Present<T>(T value, out T present)");
            using(writer.Block())
            {
                writer.WriteLine("present = value;");
                writer.WriteLine("return value;");
            }
        }
    }

    internal sealed class Body : IDisposable
    {
        public void Dispose()
        {
            active = null;
            flags = null;
            lent = null;
            lending = null;
            located = null;
            renewed = null;
            ending = null;
            receivers = null;
            released = null;
            bindings = null;
        }
    }

    private sealed class ScopeFlag(object owner) : IDisposable
    {
        public void Dispose()
        {
            _ = flags?.Remove(owner);
        }
    }
}