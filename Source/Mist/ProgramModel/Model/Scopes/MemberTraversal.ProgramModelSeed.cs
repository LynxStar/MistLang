using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Model.Scopes;

internal readonly struct MemberReach
{
    public IMistType Type { get; }
    public int Depth { get; }
    public IReadOnlyList<IConstructedType> Path { get; }
    public IReadOnlyList<IMistType> Ancestors { get; }
    public bool First { get; }

    public MemberReach(IMistType node, int depth, IReadOnlyList<IConstructedType> path, IReadOnlyList<IMistType> ancestors, bool first)
    {
        Type = node;
        Depth = depth;
        Path = path;
        Ancestors = ancestors;
        First = first;
    }
}

internal sealed class MemberTraversal
{
    private readonly IMemberTraversalAdapter adapter;
    private readonly Queue<MemberReach> queue;
    private readonly HashSet<IMistType> seen;
    private readonly List<IMistType>? closings;

    private MemberTraversal(IMemberTraversalAdapter adapter, bool trackClosings)
    {
        this.adapter = adapter;
        queue = new Queue<MemberReach>();
        seen = new HashSet<IMistType>(adapter.IdentityComparer);
        if(trackClosings)
        {
            closings = new List<IMistType>();
        }
    }

    public static void Gather(IMistType root, bool members, bool instances, IMemberTraversalAdapter adapter)
    {
        var parameterRoot = root is ITypeParameter;
        var walk = new MemberTraversal(adapter, parameterRoot || (root is IConcreteType && instances));
        walk.Run(root, members, parameterRoot);
    }

    public static bool Searches(IMemberType node, IMistType? definition)
    {
        return !(node is IConcreteType && node.Assembly.Kind == MistAssemblyKind.Ambient
            && definition is IMistType target && target.Assembly.Kind == MistAssemblyKind.Ambient);
    }

    private void Run(IMistType root, bool members, bool parameterRoot)
    {
        var ancestors = adapter.EmptyAncestors;
        queue.Enqueue(new MemberReach(root, 0, adapter.EmptyPath, ancestors, true));
        _ = seen.Add(root);
        while(queue.Count > 0)
        {
            var reach = queue.Dequeue();
            if(reach.First)
            {
                adapter.AddTypeNames(reach.Type, reach.Depth, reach.Path);
            }

            if(members || !adapter.OwesDeclarations(reach.Type))
            {
                if(reach.First)
                {
                    adapter.AddState(reach.Type, reach.Depth, reach.Path);
                }

                adapter.AddMethods(reach.Type, reach.Depth, reach.Path, !reach.First && !parameterRoot);
            }

            EnqueueBases(reach);
        }
    }

    private static MemberReach WithAncestor(MemberReach reach, IMistType ancestor)
    {
        var ancestors = new List<IMistType>(reach.Ancestors.Count + 1);
        ancestors.AddRange(reach.Ancestors);
        ancestors.Add(ancestor);
        return new MemberReach(reach.Type, reach.Depth, reach.Path, ancestors, reach.First);
    }

    private void EnqueueBases(MemberReach reach)
    {
        var node = reach.Type;
        var parent = reach;
        if(node is IAbstractType && closings is not null)
        {
            parent = WithAncestor(reach, node);
        }

        if(node is IEnumType enumeration && adapter.RuntimeBase(enumeration) is IMistType runtime)
        {
            Enqueue(runtime, parent);
        }

        if(node is IConcreteType concrete && concrete.BaseType is IMistType declared)
        {
            Enqueue(declared, parent);
        }
        else if((node is IConcreteType || node is INewtype) && adapter.ResolveBase(node) is IMistType resolved)
        {
            Enqueue(resolved, parent);
        }

        if(node is IMemberType member)
        {
            foreach(var edge in member.BaseAbstractTypes)
            {
                if(adapter.Definition(edge) is IMistType target && Searches(member, target))
                {
                    Schedule(edge, target, parent);
                }
            }
        }

        if(node is ITypeParameter constrained)
        {
            foreach(var constraint in constrained.Constraints)
            {
                if(constraint is ITypeConstraint nominal)
                {
                    Enqueue(nominal.ConstraintType, parent);
                }
            }
        }

        if(node is INewtype wrapper && wrapper.SourceType is IMistType source)
        {
            Enqueue(source, parent);
        }
    }

    private void Enqueue(IMistType edge, MemberReach reach)
    {
        if(adapter.Definition(edge) is IMistType definition)
        {
            Schedule(edge, definition, reach);
        }
    }

    private void Schedule(IMistType edge, IMistType definition, MemberReach reach)
    {
        var first = seen.Add(definition);
        if(closings is List<IMistType> tracked && edge is IConstructedType closing && definition is IAbstractType)
        {
            foreach(var ancestor in reach.Ancestors)
            {
                if(ReferenceEquals(ancestor, definition))
                {
                    return;
                }
            }

            var closed = adapter.Close(reach.Path, closing);
            foreach(var other in tracked)
            {
                if(adapter.SameContext(other, closed) && !adapter.ComparesSlots(other, closed))
                {
                    return;
                }
            }

            tracked.Add(closed);
        }
        else if(!first)
        {
            return;
        }

        var path = reach.Path;
        if(edge is IConstructedType step)
        {
            path = adapter.Append(path, step);
        }

        queue.Enqueue(new MemberReach(definition, reach.Depth + 1, path, reach.Ancestors, first));
    }
}