using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Resolution;

internal interface INestedSubstitution
{
    IConstructedType? Enclosing(IMistType member);
    IMistType Apply(IMistType member);
}

internal interface INestedSite
{
    bool Rebound();
    IMistType? Owner();
    IMistType? Declarer(IMistType named);
    IConstructedType? Enclosing(IMistType named, string? written);
    IMistType Construct(IMistType named, IConstructedType enclosing);
    IMistType Expand(ITypeAlias alias, IReadOnlyList<IMistType>? arguments, bool qualifier);
    IMistType ExpandMember(ITypeAlias alias, IReadOnlyList<IMistType> arguments, bool qualifier, IConstructedType? enclosing);
    string Slice(string text, int start, int length);
    string ArityName(string stem, int arity);
    bool Direct(string name);
    bool Family(string name, string stem, int arity);
    IMistType? Prefix(string name);
    IMistType Definition(string stem, TypeArgumentListNode args, QualifiedIdentifierNode written);
    TypeResult? Member(IMistType receiver, string name);
    INestedSubstitution Path(IMistType receiver, TypeResult found);
    IReadOnlyList<IMistType> Arguments(IMistType definition, TypeArgumentListNode? args);
    void Name(IMistType named);
    void Record(IMistType named, IReadOnlyList<IMistType> arguments, IConstructedType? enclosing, bool qualifier);
    IMistType Intern(IMistType definition, IReadOnlyList<IMistType> arguments, IConstructedType? enclosing);
    IMistType Missing(IMistType receiver, string name, QualifiedIdentifierNode? written, int index);
    bool Failed(IMistType result);
}

internal static class NestedQualification
{
    public static bool Within(IMistType? owner, IMistType? declarer)
    {
        while(owner is IMistType around)
        {
            if(ReferenceEquals(around, declarer))
            {
                return true;
            }

            owner = around.DeclaringType;
        }

        return false;
    }

    public static IMistType Close(INestedSite site, TypeResult found, string written)
    {
        var named = found.Type;
        if(!(found.Path is IReadOnlyList<IConstructedType> path && path.Count > 0)
            && !site.Rebound() && Within(site.Owner(), site.Declarer(named)))
        {
            return named;
        }

        if(site.Enclosing(named, written) is IConstructedType enclosing)
        {
            if(named is ITypeAlias alias)
            {
                return site.Expand(alias, null, false);
            }

            return site.Construct(named, enclosing);
        }

        return named;
    }

    public static IMistType Nested(INestedSite site, QualifiedIdentifierNode outer, TypeArgumentListNode args,
        QualifiedIdentifierNode name, TypeArgumentListNode? arguments, ObjectCreationNestedNode? continuation)
    {
        var current = Outer(site, outer, args);
        while(!site.Failed(current))
        {
            current = Walk(site, current, name, 0, arguments, continuation is not null);
            if(continuation is ObjectCreationNestedNode next)
            {
                name = next.Name;
                arguments = next.TypeArgs;
                continuation = next.Continuation;
            }
            else
            {
                break;
            }
        }

        return current;
    }

    public static IMistType Receiver(INestedSite site, QualifiedIdentifierNode outer, TypeArgumentListNode args,
        IReadOnlyList<ConstructedTypeQualifierNode> parts)
    {
        var current = Outer(site, outer, args);
        for(var i = 0; i < parts.Count && !site.Failed(current); i++)
        {
            var part = parts[i];
            current = Walk(site, current, part.Name, 0, part.TypeArgs, i + 1 < parts.Count);
        }

        return current;
    }

    private static IMistType Outer(INestedSite site, QualifiedIdentifierNode outer, TypeArgumentListNode args)
    {
        var stem = QualifiedNameHelper.Build(outer);
        if(Dotted(site, stem, args, args.TypeArguments.Length + 1, true, outer) is IMistType nested)
        {
            return nested;
        }

        var definition = site.Definition(stem, args, outer);
        if(site.Failed(definition))
        {
            return definition;
        }

        var own = site.Arguments(definition, args);
        if(definition is ITypeAlias alias)
        {
            return site.Expand(alias, own, true);
        }

        var enclosing = site.Enclosing(definition, null);
        site.Record(definition, own, enclosing, true);
        return site.Intern(definition, own, enclosing);
    }

    public static int PreviousDot(string stem, int before)
    {
        for(var i = before - 1; i > 0; i--)
        {
            if(stem[i] == '.')
            {
                return i;
            }
        }

        return -1;
    }

    public static IMistType? Dotted(INestedSite site, string stem, TypeArgumentListNode? args, int arity,
        bool qualifier, QualifiedIdentifierNode? written)
    {
        var split = PreviousDot(stem, stem.Length);
        if(split <= 0)
        {
            return null;
        }

        var name = stem;
        if(arity > 0)
        {
            name = site.ArityName(stem, arity);
        }

        if(site.Direct(name) || site.Family(name, stem, arity))
        {
            return null;
        }

        var count = 1;
        while(split > 0)
        {
            if(site.Prefix(site.Slice(stem, 0, split)) is IMistType prefix)
            {
                site.Name(prefix);
                var current = prefix;
                if(prefix is ITypeAlias alias)
                {
                    current = site.Expand(alias, null, true);
                }
                else if(site.Enclosing(prefix, null) is IConstructedType enclosing)
                {
                    current = site.Construct(prefix, enclosing);
                }

                if(written is QualifiedIdentifierNode syntax)
                {
                    return Walk(site, current, syntax, syntax.IDENTIFIERs.Length + 1 - count, args, qualifier);
                }

                var start = split + 1;
                while(count > 1 && !site.Failed(current))
                {
                    var end = start;
                    while(end < stem.Length && stem[end] != '.')
                    {
                        end++;
                    }

                    current = Step(site, current, site.Slice(stem, start, end - start), null, true, null, 0);
                    start = end + 1;
                    count--;
                }

                if(site.Failed(current))
                {
                    return current;
                }

                return Step(site, current, site.Slice(stem, start, stem.Length - start), args, qualifier, null, 0);
            }

            split = PreviousDot(stem, split);
            count++;
        }

        return null;
    }

    private static IMistType Walk(INestedSite site, IMistType current, QualifiedIdentifierNode name,
        int start, TypeArgumentListNode? args, bool qualifier)
    {
        var last = name.IDENTIFIERs.Length;
        for(var i = start; i <= last && !site.Failed(current); i++)
        {
            var spelling = name.IDENTIFIER.Lexeme;
            if(i > 0)
            {
                spelling = name.IDENTIFIERs[i - 1].Lexeme;
            }

            if(i == last)
            {
                return Step(site, current, spelling, args, qualifier, name, i);
            }

            current = Step(site, current, spelling, null, true, name, i);
        }

        return current;
    }

    private static IMistType Step(INestedSite site, IMistType receiver, string name, TypeArgumentListNode? args,
        bool qualifier, QualifiedIdentifierNode? written, int index)
    {
        var lookup = name;
        if(args is TypeArgumentListNode list)
        {
            lookup = site.ArityName(name, list.TypeArguments.Length + 1);
        }

        if(site.Member(receiver, lookup) is TypeResult found)
        {
            var member = found.Type;
            site.Name(member);
            var path = site.Path(receiver, found);
            var own = site.Arguments(member, args);
            var enclosing = path.Enclosing(member);
            if(member is ITypeAlias alias)
            {
                return site.ExpandMember(alias, own, qualifier, enclosing);
            }

            if(args is not null || enclosing is not null)
            {
                site.Record(member, own, enclosing, qualifier);
            }

            if(args is not null)
            {
                return site.Intern(member, own, enclosing);
            }

            return path.Apply(member);
        }

        return site.Missing(receiver, name, written, index);
    }
}