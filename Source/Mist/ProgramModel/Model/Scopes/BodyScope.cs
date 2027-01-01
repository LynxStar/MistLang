using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using SourceSpan = Storm.Runtime.SourceSpan;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramModel.Model.Scopes;

/// <summary>
/// A member body or any block nested in one: to name resolution those are the same thing. Deliberately
/// not where staticness lives: a body can be many blocks deep and the request must narrow exactly once
/// on the way out, which is the <see cref="MethodScope"/> above it.
/// </summary>
internal sealed class BodyScope : Scope
{
    private readonly BodyScope? source;
    private readonly Changes? changes;
    private State? state;

    public BodyScope(Scope parent) : base(parent)
    {
        state = new State(null);
        Identity = this;
    }

    private BodyScope(Scope parent, BodyScope source, Changes changes) : base(parent)
    {
        this.source = source;
        this.changes = changes;
        Identity = source.Identity;
    }

    internal BodyScope Identity { get; }

    private State Current => changes is null ? state! : changes.Read(source!);

    private State Writable => changes is null ? state! : changes.Write(source!);

    internal sealed class State(State? source)
    {
        internal Dictionary<string, LocalVariable> Locals { get; } = source is null
            ? [] : new(source.Locals);

        internal Dictionary<string, Method> Functions { get; } = source is null
            ? [] : new(source.Functions);

        internal Dictionary<LocalFunctionDeclarationNode, Method> FunctionsByNode { get; } = source is null
            ? new(ReferenceEqualityComparer.Instance) : new(source.FunctionsByNode, ReferenceEqualityComparer.Instance);

        internal Dictionary<LocalVariable, IMistType?> Narrowed { get; } = source is null
            ? new(ReferenceEqualityComparer.Instance) : new(source.Narrowed, ReferenceEqualityComparer.Instance);

        internal HashSet<LocalVariable> Forgotten { get; } = source is null
            ? new(ReferenceEqualityComparer.Instance) : new(source.Forgotten, ReferenceEqualityComparer.Instance);

        internal Dictionary<LocalVariable, (LocalVariable Root, bool Whole)> Aliases { get; } = source is null
            ? new(ReferenceEqualityComparer.Instance) : new(source.Aliases, ReferenceEqualityComparer.Instance);

        internal HashSet<(LocalVariable Alias, LocalVariable Root)> Rebound { get; } = source is null
            ? [] : new(source.Rebound);
    }

    // A local function can put a signature scope between two bodies. Both bodies still belong to this attempt.
    internal sealed class Changes(BodyScope root, bool nested)
    {
        private readonly Dictionary<BodyScope, (BodyScope Target, State Value)> writes = new(ReferenceEqualityComparer.Instance);

        internal BodyScope Fork()
        {
            var view = (BodyScope)View(root)!;
            return nested ? new BodyScope(view) : view;
        }

        private Scope? View(Scope? scope)
        {
            if(scope is null)
            {
                return null;
            }

            var parent = View(scope.Parent);
            return scope is BodyScope body ? new BodyScope(parent!, body, this)
                : ReferenceEquals(parent, scope.Parent) ? scope : scope.WithParent(parent!);
        }

        internal State Read(BodyScope original)
        {
            return writes.TryGetValue(original.Identity, out var entry) ? entry.Value : original.Current;
        }

        internal State Write(BodyScope original)
        {
            if(!writes.TryGetValue(original.Identity, out var entry))
            {
                entry = (original, new State(original.Current));
                writes.Add(original.Identity, entry);
            }

            return entry.Value;
        }

        internal void Apply()
        {
            foreach(var (target, value) in writes.Values)
            {
                if(nested || !ReferenceEquals(target, root))
                {
                    var enclosing = target.Writable;
                    enclosing.Forgotten.UnionWith(value.Forgotten);
                    enclosing.Rebound.UnionWith(value.Rebound);
                }
                else if(target.changes is { } outer)
                {
                    outer.writes[target.Identity] = (target.source!, value);
                }
                else
                {
                    target.state = value;
                }
            }
        }
    }

    public IReadOnlyDictionary<string, LocalVariable> Locals => Current.Locals;

    /// <summary>
    /// Keyed by node rather than by name so a declaration whose name is refused as a duplicate still
    /// binds its own body rather than the first declaration's.
    /// </summary>
    public IReadOnlyDictionary<LocalFunctionDeclarationNode, Method> LocalFunctions => Current.FunctionsByNode;

    /// <summary>
    /// What a `??=` established about a local for the statements after it in this scope and its
    /// nested scopes: the non-void type it now holds, or null once a later assignment could have
    /// made it void again. Lexical rather than flow-sensitive, as the optional-types spec words it.
    /// </summary>
    public void Narrow(LocalVariable local, IMistType? type)
    {
        if(type is not null)
        {
            Writable.Narrowed[local] = type;
            return;
        }

        foreach(var sharing in Sharing(this, local))
        {
            Writable.Narrowed[sharing] = null;
        }
    }

    public void Alias(LocalVariable alias, LocalVariable root, bool whole)
    {
        var (resolved, resolvedWhole) = Resolve(this, root);
        Writable.Aliases[alias] = (resolved, whole && resolvedWhole);
    }

    public static void Rebind(Scope scope, LocalVariable alias, LocalVariable? source)
    {
        Forget(scope, alias);
        if(source is null)
        {
            return;
        }

        Forget(scope, source);
        for(var current = scope; current is not null; current = current.Parent)
        {
            if(current is BodyScope body)
            {
                _ = body.Writable.Rebound.Add((alias, source));
            }
        }
    }

    /// <summary>
    /// Ends a narrowing at a write whose value the binder cannot see: at once in the scope it binds in, and in each
    /// enclosing body scope only once the statement there that holds the write is bound (<see cref="Settle"/>), so a
    /// sibling branch bound later still reads the narrowing its own path keeps.
    /// </summary>
    public static void Forget(Scope scope, LocalVariable local)
    {
        foreach(var sharing in Sharing(scope, local))
        {
            ForgetOne(scope, sharing);
        }
    }

    public static void ForgetInside(Scope scope, LocalVariable holder)
    {
        var root = Resolve(scope, holder).Root;

        foreach(var (alias, (aliasRoot, whole)) in Aliases(scope))
        {
            if(!whole && ReferenceEquals(aliasRoot, root))
            {
                ForgetOne(scope, alias);
            }
        }
    }

    private static void ForgetOne(Scope scope, LocalVariable local)
    {
        var innermost = true;

        for(var current = scope; current is not null; current = current.Parent)
        {
            if(current is not BodyScope body)
            {
                continue;
            }

            if(innermost)
            {
                body.Writable.Narrowed[local] = null;
                innermost = false;
            }
            else
            {
                _ = body.Writable.Forgotten.Add(local);
            }
        }
    }

    private static List<LocalVariable> Sharing(Scope scope, LocalVariable local)
    {
        var (root, whole) = Resolve(scope, local);
        var sharing = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance) { whole ? root : local };

        foreach(var (alias, (aliasRoot, aliasWhole)) in Aliases(scope))
        {
            if(ReferenceEquals(aliasRoot, root) && (whole || !aliasWhole))
            {
                _ = sharing.Add(alias);
            }
        }

        var rebinding = new List<(LocalVariable Alias, LocalVariable Root)>();
        for(var current = scope; current is not null; current = current.Parent)
        {
            if(current is BodyScope body)
            {
                rebinding.AddRange(body.Current.Rebound);
            }
        }

        if(rebinding.Count == 0)
        {
            return [.. sharing];
        }

        var aliasesInScope = Aliases(scope).ToList();
        var oldCount = 0;
        while(oldCount != sharing.Count)
        {
            oldCount = sharing.Count;
            foreach(var (alias, possible) in rebinding)
            {
                if(sharing.Contains(alias) || sharing.Contains(possible))
                {
                    _ = sharing.Add(alias);
                    _ = sharing.Add(possible);
                }
            }

            foreach(var (alias, (aliased, _)) in aliasesInScope)
            {
                if(sharing.Contains(alias) || sharing.Contains(aliased))
                {
                    _ = sharing.Add(alias);
                    _ = sharing.Add(aliased);
                }
            }
        }

        return [.. sharing];
    }

    private static (LocalVariable Root, bool Whole) Resolve(Scope scope, LocalVariable local)
    {
        for(var current = scope; current is not null; current = current.Parent)
        {
            if(current is BodyScope body && body.Current.Aliases.TryGetValue(local, out var resolved))
            {
                return resolved;
            }
        }

        return (local, true);
    }

    private static IEnumerable<KeyValuePair<LocalVariable, (LocalVariable Root, bool Whole)>> Aliases(Scope scope)
    {
        for(var current = scope; current is not null; current = current.Parent)
        {
            if(current is BodyScope body)
            {
                foreach(var alias in body.Current.Aliases)
                {
                    yield return alias;
                }
            }
        }
    }

    public static void Forget(Scope scope, IEnumerable<string> names)
    {
        foreach(var name in names)
        {
            if(LocalNamed(scope, name) is { } local)
            {
                Forget(scope, local);
            }
        }
    }

    public void Settle()
    {
        foreach(var local in Current.Forgotten)
        {
            Writable.Narrowed[local] = null;
        }

        Writable.Forgotten.Clear();
    }

    private static LocalVariable? LocalNamed(Scope scope, string name)
    {
        for(var current = scope; current is not null; current = current.Parent)
        {
            if(current is BodyScope body && body.Current.Locals.TryGetValue(name, out var local))
            {
                return local;
            }
        }

        return null;
    }

    public static IMistType? NarrowedIn(Scope scope, LocalVariable local)
    {
        for(var current = scope; current is not null; current = current.Parent)
        {
            if(current is BodyScope body && body.Current.Narrowed.TryGetValue(local, out var type))
            {
                return type;
            }
        }

        return null;
    }

    protected override LookupResult LookupSelf(LookupRequest request)
    {
        // A local is neither instance nor static state, so member visibility does not apply: one
        // declared in a static member's body is reachable from it.
        if(Current.Locals.TryGetValue(request.Name, out var local))
        {
            return new VariableResult(local);
        }

        return Current.Functions.TryGetValue(request.Name, out var function)
            ? new MethodGroupResult([function])
            : new NotFoundResult();
    }

    /// <summary>
    /// An outer scope declaring the name is shadowing, not a conflict.
    /// </summary>
    public void DeclareLocal(LocalVariable local, SyntaxNode declaration, DiagnosticBag diagnostics, SourceSpan? nameSpan = null)
    {
        if(local.IsDiscard)
        {
            return;
        }

        if(Current.Functions.ContainsKey(local.Name) || !Writable.Locals.TryAdd(local.Name, local))
        {
            diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.DuplicateLocalVariable, declaration, nameSpan ?? declaration.Span, null, new NameValue(local.Name));
        }
    }

    public void DeclareLocalFunction(LocalFunctionDeclarationNode node, Method function, DiagnosticBag diagnostics)
    {
        Writable.FunctionsByNode[node] = function;

        if(Current.Locals.ContainsKey(function.Name) || !Writable.Functions.TryAdd(function.Name, function))
        {
            diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.DuplicateLocalFunction, node, null, new NameValue(function.Name));
        }
    }
}