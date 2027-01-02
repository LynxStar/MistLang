using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction;

internal sealed class DropHierarchy
{
    private readonly IDropFacts facts;
    private readonly DropDecisions decisions;
    private readonly Dictionary<IConcreteType, List<IConcreteType>> children;

    public DropHierarchy(IDropFacts facts)
    {
        this.facts = facts;
        decisions = new DropDecisions(facts);
        children = new Dictionary<IConcreteType, List<IConcreteType>>(facts.Identity);
    }

    public void Run(IEnumerable<IMistType> roots)
    {
        var types = new List<IConcreteType>();
        var seen = new HashSet<IConcreteType>(facts.Identity);
        Collect(roots, types, seen);
        MarkSubclassDrops(types);
    }

    private static void Collect(IEnumerable<IMistType> roots, List<IConcreteType> types, HashSet<IConcreteType> seen)
    {
        foreach(var root in roots)
        {
            if(root is IMemberType member)
            {
                CollectMember(member, types, seen);
            }
        }
    }

    private static void CollectMember(IMemberType member, List<IConcreteType> types, HashSet<IConcreteType> seen)
    {
        if(member is IConcreteType concrete)
        {
            if(!seen.Add(concrete))
            {
                return;
            }

            types.Add(concrete);
        }

        Collect(member.NestedTypes, types, seen);
    }

    public void MarkSubclassDrops(IReadOnlyList<IConcreteType> types)
    {
        foreach(var node in types)
        {
            if(node is IClassType && DropDecisions.Definition(node.BaseType) is IClassType parent)
            {
                if(!children.ContainsKey(parent))
                {
                    children.Add(parent, new List<IConcreteType>());
                }

                children[parent].Add(node);
            }
        }

        var levels = new List<List<IConcreteType>>();
        foreach(var node in types)
        {
            if(node is IClassType && !node.IsSealed && children.ContainsKey(node))
            {
                var depth = Depth(node);
                while(levels.Count <= depth)
                {
                    levels.Add(new List<IConcreteType>());
                }

                levels[depth].Add(node);
            }
        }

        var changed = true;
        while(changed)
        {
            changed = false;
            foreach(var level in levels)
            {
                foreach(var node in level)
                {
                    if(!facts.Marked(node) && !DropDecisions.Declares(node)
                        && !decisions.Inherits(node) && DescendantReleases(node))
                    {
                        facts.Mark(node);
                        changed = true;
                    }
                }
            }
        }
    }

    private int Depth(IConcreteType node)
    {
        var seen = new HashSet<IConcreteType>(facts.Identity);
        var next = node;
        while(next is IConcreteType current)
        {
            if(!seen.Add(current))
            {
                break;
            }

            next = DropDecisions.Definition(current.BaseType);
        }

        return seen.Count;
    }

    private bool DescendantReleases(IConcreteType node)
    {
        var seen = new HashSet<IConcreteType>(facts.Identity);
        var pending = new Stack<IConcreteType>(children[node]);
        while(pending.Count > 0)
        {
            var child = pending.Pop();
            if(seen.Add(child))
            {
                if(DropDecisions.Declares(child) || decisions.ReleasesFields(child))
                {
                    return true;
                }

                if(children.ContainsKey(child))
                {
                    foreach(var deeper in children[child])
                    {
                        pending.Push(deeper);
                    }
                }
            }
        }

        return false;
    }
}