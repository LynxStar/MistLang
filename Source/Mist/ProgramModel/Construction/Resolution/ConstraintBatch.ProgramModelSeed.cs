using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed class ConstraintBatch
{
    private readonly IConstraintSite site;
    private readonly List<PendingBounds> groups;

    public ConstraintBatch(IConstraintSite site)
    {
        this.site = site;
        groups = new List<PendingBounds>();
    }

    public static ConstraintNode At(ConstraintListNode list, int index)
    {
        if(index == 0)
        {
            return list.Constraint;
        }

        return list.Constraints[index - 1];
    }

    public static void Direct(ConstraintListNode list, ITypeParameter target, IConstraintSite site)
    {
        for(var i = 0; i <= list.Constraints.Length; i++)
        {
            var node = At(list, i);
            site.Append(target, site.Bind(node, target, ConstraintValidation.Kind(node)));
        }

        _ = ConstraintValidation.Validate(target, list, 0, target.Constraints.Count, site);
    }

    internal PendingBounds? GroupFor(ITypeParameter target)
    {
        foreach(var group in groups)
        {
            if(ReferenceEquals(group.Target, target))
            {
                return group;
            }
        }

        return null;
    }

    internal PendingBounds Add(ITypeParameter target, GenericConstraintClauseWhereClauseNode clause)
    {
        var group = GetOrAdd(target, clause);
        var list = clause.Constraints;
        for(var i = 0; i <= list.Constraints.Length; i++)
        {
            group.Nodes.Add(At(list, i));
        }

        return group;
    }

    private PendingBounds GetOrAdd(ITypeParameter target, GenericConstraintClauseWhereClauseNode clause)
    {
        if(GroupFor(target) is PendingBounds existing)
        {
            return existing;
        }

        IConstraintBinder binder = site;
        if(site.IsPack(target))
        {
            binder = site.PackScope(target);
        }

        var group = new PendingBounds(target, clause, binder);
        groups.Add(group);
        return group;
    }

    public bool Complete(ITypeParameter target, Func<bool> found)
    {
        if(GroupFor(target) is PendingBounds group)
        {
            group.Until(site, found);
            return true;
        }

        return false;
    }

    public void Finish()
    {
        foreach(var group in groups)
        {
            group.Until(site, null);
        }
    }
}

internal sealed class PendingBounds
{
    public ITypeParameter Target { get; }
    public GenericConstraintClauseWhereClauseNode First { get; }
    public List<ConstraintNode> Nodes { get; }
    public int Start { get; set; }
    private readonly IConstraintBinder binder;
    private int next;

    public PendingBounds(ITypeParameter target, GenericConstraintClauseWhereClauseNode first, IConstraintBinder binder)
    {
        Target = target;
        First = first;
        Nodes = new List<ConstraintNode>();
        Start = target.Constraints.Count;
        this.binder = binder;
        next = 0;
    }

    public void Until(IConstraintSite site, Func<bool>? found)
    {
        while(next < Nodes.Count)
        {
            // Nested lookup may finish a later bound before this one returns.
            var position = Target.Constraints.Count;
            var node = Nodes[next];
            next++;
            var bound = binder.Bind(node, Target, ConstraintValidation.Kind(node));
            site.Insert(Target, position, bound);
            if(found is Func<bool> stop && stop())
            {
                return;
            }
        }
    }
}