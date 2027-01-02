using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

public static class TypeGraphWalk
{
    public static bool Any(IMistType node, TypeWalkRole parts, ITypeWalkAdapter adapter, Func<IMistType, bool> matches)
    {
        var state = new TypeWalkState(parts, adapter, matches, null);
        _ = state.Visit(node);
        return state.Found;
    }

    public static void Visit(IMistType node, TypeWalkRole parts, ITypeWalkAdapter adapter, Action<IMistType> visit)
    {
        _ = Any(node, parts, adapter, part => { visit(part); return false; });
    }

    public static IMistType Rewrite(IMistType node, TypeWalkRole parts, ITypeWalkAdapter adapter, Func<IMistType, IMistType> replace)
    {
        return new TypeWalkState(parts, adapter, null, replace).Visit(node);
    }
}

internal sealed class TypeWalkState
{
    private readonly TypeWalkRole parts;
    private readonly ITypeWalkAdapter adapter;
    private readonly Func<IMistType, bool>? matches;
    private readonly Func<IMistType, IMistType>? replace;
    private readonly HashSet<IMistType> path;
    public bool Found { get; private set; }

    public TypeWalkState(TypeWalkRole parts, ITypeWalkAdapter adapter, Func<IMistType, bool>? matches, Func<IMistType, IMistType>? replace)
    {
        this.parts = parts;
        this.adapter = adapter;
        this.matches = matches;
        this.replace = replace;
        path = new HashSet<IMistType>(adapter.IdentityComparer);
        Found = false;
    }

    public IMistType Visit(IMistType node)
    {
        if(Found || !path.Add(node))
        {
            return node;
        }

        if(matches is Func<IMistType, bool> match)
        {
            Found = match(node);
        }

        var replacement = node;
        if(replace is Func<IMistType, IMistType> change)
        {
            replacement = change(node) ?? node;
        }

        var result = replacement;
        if(!Found && ReferenceEquals(node, replacement))
        {
            result = Descend(node);
        }

        _ = path.Remove(node);
        return result;
    }

    private IMistType? One(TypeWalkRole role, IMistType? child)
    {
        if(child is IMistType present)
        {
            if((parts & role) != 0)
            {
                return Visit(present);
            }

            return present;
        }

        return null;
    }

    private IReadOnlyList<IMistType> Many(IMistType owner, TypeWalkShape shape)
    {
        var children = shape.Items;
        if((parts & shape.Role) == 0)
        {
            return children;
        }

        List<IMistType>? changed = null;
        for(var i = 0; !Found && i < children.Count; i++)
        {
            var selected = true;
            if(shape.Role == TypeWalkRole.Arguments && (parts & shape.Role) != shape.Role)
            {
                var role = TypeWalkRole.TypeArgument;
                if(adapter.IsDependentArgument(owner, i))
                {
                    role = TypeWalkRole.DependentArgument;
                }

                selected = (parts & role) != 0;
            }

            if(selected)
            {
                var child = Visit(children[i]);
                if(!ReferenceEquals(child, children[i]))
                {
                    changed ??= new List<IMistType>(children);

                    if(changed is List<IMistType> writable)
                    {
                        writable[i] = child;
                    }
                }
            }
        }

        if(changed is List<IMistType> result)
        {
            return result;
        }

        return children;
    }

    private IMistType Descend(IMistType node)
    {
        if(adapter.Describe(node) is TypeWalkShape shape)
        {
            if(shape.IsAlias && replace is not null)
            {
                return node;
            }

            var child = shape.Child;
            if(shape.ChildFirst)
            {
                child = One(shape.ChildRole, child);
            }

            var items = Many(node, shape);
            if(!shape.ChildFirst)
            {
                child = One(shape.ChildRole, child);
            }

            if(replace is not null && !shape.IsAlias
                && (!ReferenceEquals(items, shape.Items) || !ReferenceEquals(child, shape.Child)))
            {
                return adapter.Rebuild(node, shape, items, child ?? node);
            }
        }

        return node;
    }
}