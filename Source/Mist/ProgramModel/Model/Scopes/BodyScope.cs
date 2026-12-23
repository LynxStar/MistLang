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
internal sealed class BodyScope(Scope parent) : Scope(parent)
{
    private readonly Dictionary<string, LocalVariable> locals = [];

    private readonly Dictionary<string, Method> functions = [];

    private readonly Dictionary<LocalFunctionDeclarationNode, Method> functionsByNode = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<LocalVariable, IMistType?> narrowed = new(ReferenceEqualityComparer.Instance);

    private readonly HashSet<LocalVariable> forgotten = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<LocalVariable, (LocalVariable Root, bool Whole)> aliases = new(ReferenceEqualityComparer.Instance);

    private readonly HashSet<(LocalVariable Alias, LocalVariable Root)> rebound = [];

    public IReadOnlyDictionary<string, LocalVariable> Locals => locals;

    /// <summary>
    /// Keyed by node rather than by name so a declaration whose name is refused as a duplicate still
    /// binds its own body rather than the first declaration's.
    /// </summary>
    public IReadOnlyDictionary<LocalFunctionDeclarationNode, Method> LocalFunctions => functionsByNode;

    /// <summary>
    /// What a `??=` established about a local for the statements after it in this scope and its
    /// nested scopes: the non-void type it now holds, or null once a later assignment could have
    /// made it void again. Lexical rather than flow-sensitive, as the optional-types spec words it.
    /// </summary>
    public void Narrow(LocalVariable local, IMistType? type)
    {
        if(type is not null)
        {
            narrowed[local] = type;
            return;
        }

        foreach(var sharing in Sharing(this, local))
        {
            narrowed[sharing] = null;
        }
    }

    public void Alias(LocalVariable alias, LocalVariable root, bool whole)
    {
        var (resolved, resolvedWhole) = Resolve(this, root);
        aliases[alias] = (resolved, whole && resolvedWhole);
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
                _ = body.rebound.Add((alias, source));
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
                body.narrowed[local] = null;
                innermost = false;
            }
            else
            {
                _ = body.forgotten.Add(local);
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
                rebinding.AddRange(body.rebound);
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
            if(current is BodyScope body && body.aliases.TryGetValue(local, out var resolved))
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
                foreach(var alias in body.aliases)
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
        foreach(var local in forgotten)
        {
            narrowed[local] = null;
        }

        forgotten.Clear();
    }

    private static LocalVariable? LocalNamed(Scope scope, string name)
    {
        for(var current = scope; current is not null; current = current.Parent)
        {
            if(current is BodyScope body && body.locals.TryGetValue(name, out var local))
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
            if(current is BodyScope body && body.narrowed.TryGetValue(local, out var type))
            {
                return type;
            }
        }

        return null;
    }

    public Action Remember()
    {
        return restoring(locals) + restoring(functions) + restoring(functionsByNode) + restoring(narrowed)
            + restoring(forgotten) + restoring(aliases) + restoring(rebound);

        static Action restoring<T>(ICollection<T> held)
        {
            T[] remembered = [.. held];

            return () =>
            {
                held.Clear();

                foreach(var item in remembered)
                {
                    held.Add(item);
                }
            };
        }
    }

    protected override LookupResult LookupSelf(LookupRequest request)
    {
        // A local is neither instance nor static state, so member visibility does not apply: one
        // declared in a static member's body is reachable from it.
        if(locals.TryGetValue(request.Name, out var local))
        {
            return new VariableResult(local);
        }

        return functions.TryGetValue(request.Name, out var function)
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

        if(functions.ContainsKey(local.Name) || !locals.TryAdd(local.Name, local))
        {
            diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.DuplicateLocalVariable, declaration, nameSpan ?? declaration.Span, null, new NameValue(local.Name));
        }
    }

    public void DeclareLocalFunction(LocalFunctionDeclarationNode node, Method function, DiagnosticBag diagnostics)
    {
        functionsByNode[node] = function;

        if(locals.ContainsKey(function.Name) || !functions.TryAdd(function.Name, function))
        {
            diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.DuplicateLocalFunction, node, null, new NameValue(function.Name));
        }
    }
}