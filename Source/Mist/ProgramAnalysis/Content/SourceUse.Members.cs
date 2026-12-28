using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Content;

internal readonly record struct MemberUse(
    object Site, SyntaxNode At, IReadOnlyList<Expression> About, IMistType? Receiver,
    object Member, AccessDirection Direction, object? ImplicitThrough = null, bool OnSelf = false)
{
    public string Name => Member is Field storage ? storage.Name : new SlotMember(Member).Name;
    public Accessibility Accessibility => Member is Field storage ? storage.Modifiers.Accessibility : new SlotMember(Member).Modifiers.Accessibility;
    public MistType? Declaring => Member switch
    {
        Field storage => storage.DeclaringType,
        Property property => property.DeclaringType,
        Indexer indexer => indexer.DeclaringType,
        Method method => method.DeclaringType,
        _ => null,
    };

    public string? NameAtSite => Lookup.Name;
    public MistType? DeclaringAtSite => Declaring ?? AccessDomains.Definition(Lookup.Result switch
    {
        FieldResult storage => storage.DeclaringType,
        PropertyResult property => property.DeclaringType,
        _ => null,
    });

    private (string? Name, LookupResult? Result) Lookup => Site switch
    {
        MemberAccessExpression access => (access.MemberName, access.Member),
        ObjectInitializerAssignment entry => (entry.MemberName, entry.Member),
        PropertySubpattern part => (part.MemberName, part.Member),
        _ => (Name, null),
    };
}

internal readonly partial record struct SourceUse
{
    // A declared use survives a discard, a missing accessor and an unreachable branch.
    public static IReadOnlyList<MemberUse> MembersIn(IReadOnlyList<object> nodes, IReadOnlyDictionary<object, Expression>? assignedBy = null)
    {
        var receivers = new UseReceivers(nodes);
        var members = new List<MemberUse>();
        foreach(var node in nodes)
        {
            Of(node, assignedBy?.GetValueOrDefault(node)).AddMembers(receivers, members);
        }

        return members;
    }

    private void AddMembers(UseReceivers receivers, List<MemberUse> members)
    {
        if(Access.Index is { } index)
        {
            var site = index.Site;
            var receiver = receivers.Of(site);
            if(Access.Place.Indexer is { } selected)
            {
                var use = new MemberUse(site, site.Node, [site], receiver, selected, Access.Direction, OnSelf: Access.Place.OnSelf);
                members.Add(use);
                if(index.FromEnd is { } count)
                {
                    members.Add(new(site, site.Node, use.About, receiver, count, AccessDirection.Read, ImplicitThrough: selected));
                }
            }
            else if(site.Slice is { } slice)
            {
                AddReads(members, site.Node, [site], receiver, CountedReads.Declared(null, slice));
            }

            return;
        }

        if(List is { } list)
        {
            AddReads(members, list.Node, [], receivers.Of(list), CountedReads.Declared(list.Reads, list.Slice));
            return;
        }

        if(Entry is { } entry && SourcePlace.MemberOf(entry.Member) is { } initialized and (Field or Property))
        {
            members.Add(new(entry, entry.Node, [], receivers.Of(entry), initialized, AccessDirection.Write));
            return;
        }

        if(Site is PropertySubpattern part && SourcePlace.ReadMember(part) is { } tested and (Field or Property))
        {
            members.Add(new(part, part.Node, [], receivers.Of(part), tested, AccessDirection.Read));
            return;
        }

        if(Site is Expression expression
            && (Access.Place.Member ?? Access.Place.Extension ?? (object?)Call?.Selected ?? Deferred?.Method ?? Allocation?.Constructor) is { } member)
        {
            members.Add(new(expression, expression.Node, [expression], receivers.Of(expression), member, Access.Direction, OnSelf: Access.Place.OnSelf));
        }
    }

    private void AddReads(List<MemberUse> members, SyntaxNode at, IReadOnlyList<Expression> about, IMistType? receiver, IReadOnlyList<object> reads)
    {
        foreach(var member in reads)
        {
            members.Add(new(Site, at, about, receiver, member, AccessDirection.Read, ImplicitThrough: Site));
        }
    }
}