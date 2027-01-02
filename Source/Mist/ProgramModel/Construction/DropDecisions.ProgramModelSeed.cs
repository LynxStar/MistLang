using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Construction;

internal interface IDropFacts
{
    IEqualityComparer<IConcreteType> Identity { get; }

    bool Marked(IConcreteType node);

    void Mark(IConcreteType node);

    bool Disposable(IConcreteType node);

    bool Owned(IConcreteType node);

    IEnumerable<IMistType> Storage(IConcreteType node);

    IMistType? ArrayElement(IMistType node);

    IReadOnlyList<IMistType> Payloads(IMistType node);

    IUnionType? Union(IMistType node);

    IMistType? Inner(IUnionType union);

    bool Awaits(IMistType node);

    bool IsTask(IMistType node);
}

internal sealed class DropDecisions
{
    private readonly IDropFacts facts;
    private readonly HashSet<IConcreteType> path;

    public DropDecisions(IDropFacts facts)
    {
        this.facts = facts;
        path = new HashSet<IConcreteType>(facts.Identity);
    }

    internal static IConcreteType? Definition(IMistType? node)
    {
        if(node is IConstructedType constructed)
        {
            return constructed.Definition as IConcreteType;
        }

        return node as IConcreteType;
    }

    internal static bool Declares(IConcreteType node)
    {
        if(!node.Modifiers.IsIntrinsic)
        {
            foreach(var method in node.Methods)
            {
                if(method.Name == "Drop" && method.Parameters.Count == 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static bool HoldsDrops(IDropFacts facts, IConcreteType node)
    {
        var discipline = node.Modifiers.Discipline;
        return discipline == SubstructuralDiscipline.Linear || discipline == SubstructuralDiscipline.Relevant || facts.Owned(node);
    }

    public static bool InheritsDisposal(IDropFacts facts, IMistType node)
    {
        return Definition(node) is IConcreteType concrete && facts.Disposable(concrete)
            && Definition(concrete.BaseType) is IConcreteType parent && facts.Disposable(parent);
    }

    public bool Synthesizes(IConcreteType node)
    {
        if(Declares(node) || (node is IStructType && Inherits(node)) || !path.Add(node))
        {
            return false;
        }

        var answer = ReleasesFields(node)
            || (node is IClassType && !node.IsSealed && facts.Marked(node) && !Inherits(node));
        _ = path.Remove(node);
        return answer;
    }

    public bool SynthesizesInChain(IConcreteType node)
    {
        var seen = new HashSet<IConcreteType>(facts.Identity);
        var next = node;
        while(next is IConcreteType current)
        {
            if(!seen.Add(current))
            {
                break;
            }

            if(Synthesizes(current))
            {
                return true;
            }

            next = Definition(current.BaseType);
        }

        return false;
    }

    internal bool Inherits(IConcreteType node)
    {
        var seen = new HashSet<IConcreteType>(facts.Identity);
        var next = Definition(node.BaseType);
        while(next is IConcreteType current)
        {
            if(!seen.Add(current))
            {
                break;
            }

            if(Declares(current) || (current is not IStructType && Synthesizes(current)))
            {
                return true;
            }

            next = Definition(current.BaseType);
        }

        return false;
    }

    internal bool ReleasesFields(IConcreteType node)
    {
        if(!Declares(node) && HoldsDrops(facts, node))
        {
            foreach(var slot in facts.Storage(node))
            {
                if(Droppable(slot))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public bool Droppable(IMistType node)
    {
        return Releases(node) || IsDisciplinedParameter(node) || facts.Awaits(node);
    }

    private bool Releases(IMistType node)
    {
        if(facts.ArrayElement(node) is IMistType element)
        {
            return Droppable(element);
        }

        foreach(var payload in facts.Payloads(node))
        {
            if(Droppable(payload))
            {
                return true;
            }
        }

        if(facts.Union(node) is IUnionType union)
        {
            if(facts.Inner(union) is IMistType inner)
            {
                return Releases(inner);
            }

            foreach(var member in union.Constituents)
            {
                if(Droppable(member) || facts.IsTask(member))
                {
                    return true;
                }
            }

            return false;
        }

        return Definition(node) is IConcreteType concrete
            && ((facts.Disposable(concrete) && !InheritsDisposal(facts, concrete))
                || Declares(concrete) || Synthesizes(concrete) || Inherits(concrete));
    }

    private bool IsDisciplinedParameter(IMistType node)
    {
        var candidate = node;
        if(node is not ITypeParameter && facts.Union(node) is IUnionType union)
        {
            candidate = facts.Inner(union);
        }

        if(candidate is ITypeParameter parameter)
        {
            foreach(var constraint in parameter.Constraints)
            {
                var kind = constraint.Kind;
                if(kind is TypeParameterConstraintKind.Linear or TypeParameterConstraintKind.Affine
                    or TypeParameterConstraintKind.Relevant or TypeParameterConstraintKind.Owned)
                {
                    return true;
                }
            }
        }

        return false;
    }
}