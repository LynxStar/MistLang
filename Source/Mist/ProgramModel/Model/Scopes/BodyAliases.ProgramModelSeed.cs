using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Model.Scopes;

internal interface IAliasName
{
}

internal interface IAliasBody
{
    IAliasBody? Enclosing { get; }

    AliasFacts Facts { get; }

    AliasFacts Changing { get; }
}

internal readonly struct AliasTarget(IAliasName root, bool whole)
{
    public IAliasName Root { get; } = root;

    public bool Whole { get; } = whole;
}

internal sealed class AliasFacts
{
    public AliasFacts()
    {
        Aliases = new(ReferenceEqualityComparer.Instance);
        Narrowed = new(ReferenceEqualityComparer.Instance);
        Forgotten = new(ReferenceEqualityComparer.Instance);
        Rebound = [];
    }

    private AliasFacts(AliasFacts source)
    {
        Aliases = new(source.Aliases, ReferenceEqualityComparer.Instance);
        Narrowed = new(source.Narrowed, ReferenceEqualityComparer.Instance);
        Forgotten = new(source.Forgotten, ReferenceEqualityComparer.Instance);
        Rebound = new(source.Rebound);
    }

    internal Dictionary<IAliasName, AliasTarget> Aliases { get; }

    internal Dictionary<IAliasName, IMistType?> Narrowed { get; }

    internal HashSet<IAliasName> Forgotten { get; }

    internal HashSet<(IAliasName Alias, IAliasName Source)> Rebound { get; }

    public AliasFacts Copy()
    {
        return new AliasFacts(this);
    }

    public void AbsorbNested(AliasFacts nested)
    {
        Forgotten.UnionWith(nested.Forgotten);
        Rebound.UnionWith(nested.Rebound);
    }

    public void Settle()
    {
        foreach(var name in Forgotten)
        {
            Narrowed[name] = null;
        }

        Forgotten.Clear();
    }
}

internal static class BodyAliases
{
    public static IMistType? NarrowedIn(IAliasBody? innermost, IAliasName name)
    {
        for(var body = innermost; body is not null; body = body.Enclosing)
        {
            if(body.Facts.Narrowed.TryGetValue(name, out var narrowed))
            {
                return narrowed;
            }
        }

        return null;
    }

    public static void Narrow(IAliasBody body, IAliasName name, IMistType? to)
    {
        if(to is not null)
        {
            body.Changing.Narrowed[name] = to;
            return;
        }

        foreach(var sharing in Sharing(body, name))
        {
            body.Changing.Narrowed[sharing] = null;
        }
    }

    public static void Alias(IAliasBody body, IAliasName alias, IAliasName root, bool whole)
    {
        var target = Resolve(body, root);
        body.Changing.Aliases[alias] = new AliasTarget(target.Root, whole && target.Whole);
    }

    public static void Rebind(IAliasBody? innermost, IAliasName alias, IAliasName? source)
    {
        Forget(innermost, alias);
        if(source is null)
        {
            return;
        }

        Forget(innermost, source);
        for(var body = innermost; body is not null; body = body.Enclosing)
        {
            _ = body.Changing.Rebound.Add((alias, source));
        }
    }

    public static void Forget(IAliasBody? innermost, IAliasName name)
    {
        foreach(var sharing in Sharing(innermost, name))
        {
            ForgetOne(innermost, sharing);
        }
    }

    public static void ForgetInside(IAliasBody? innermost, IAliasName holder)
    {
        var root = Resolve(innermost, holder).Root;
        for(var body = innermost; body is not null; body = body.Enclosing)
        {
            foreach(var (alias, target) in body.Facts.Aliases)
            {
                if(!target.Whole && ReferenceEquals(target.Root, root))
                {
                    ForgetOne(innermost, alias);
                }
            }
        }
    }

    private static AliasTarget Resolve(IAliasBody? innermost, IAliasName name)
    {
        for(var body = innermost; body is not null; body = body.Enclosing)
        {
            if(body.Facts.Aliases.TryGetValue(name, out var target))
            {
                return target;
            }
        }

        return new AliasTarget(name, true);
    }

    private static void ForgetOne(IAliasBody? innermost, IAliasName name)
    {
        if(innermost is null)
        {
            return;
        }

        innermost.Changing.Narrowed[name] = null;
        for(var body = innermost.Enclosing; body is not null; body = body.Enclosing)
        {
            _ = body.Changing.Forgotten.Add(name);
        }
    }

    private static HashSet<IAliasName> Sharing(IAliasBody? innermost, IAliasName name)
    {
        var target = Resolve(innermost, name);
        var sharing = new HashSet<IAliasName>(ReferenceEqualityComparer.Instance) { target.Whole ? target.Root : name };
        var links = new List<(IAliasName Left, IAliasName Right)>();
        for(var body = innermost; body is not null; body = body.Enclosing)
        {
            foreach(var (alias, aliased) in body.Facts.Aliases)
            {
                if(ReferenceEquals(aliased.Root, target.Root) && (target.Whole || !aliased.Whole))
                {
                    _ = sharing.Add(alias);
                }
            }

            links.AddRange(body.Facts.Rebound);
        }

        if(links.Count != 0)
        {
            AddAliases(links, innermost);
            Close(sharing, links);
        }

        return sharing;
    }

    private static void AddAliases(List<(IAliasName Left, IAliasName Right)> links, IAliasBody? innermost)
    {
        for(var body = innermost; body is not null; body = body.Enclosing)
        {
            foreach(var (alias, target) in body.Facts.Aliases)
            {
                links.Add((alias, target.Root));
            }
        }
    }

    private static void Close(HashSet<IAliasName> sharing, List<(IAliasName Left, IAliasName Right)> links)
    {
        var before = 0;
        while(before != sharing.Count)
        {
            before = sharing.Count;
            foreach(var (left, right) in links)
            {
                if(sharing.Contains(left) || sharing.Contains(right))
                {
                    _ = sharing.Add(left);
                    _ = sharing.Add(right);
                }
            }
        }
    }
}