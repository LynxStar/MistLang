using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction;

internal interface IDefaultClosing
{
    IMistType ArgumentFor(ITypeParameter parameter);
}

internal interface IDefaultSources
{
    IEnumerable<IMistType> ZeroSources(IConcreteType declaration);

    ITupleType? NewtypeShape(IMistType held);

    IReadOnlyList<IMistType>? PackElements(IMistType held);

    IMistType? SpreadOperand(IMistType held);

    ITypeParameter? PackOf(ITypeParameter parameter);

    IDefaultClosing Closing(IConstructedType construction);
}

internal sealed class DefaultDependencies(IDefaultSources sources)
{
    private readonly HashSet<IConcreteType> visiting = [];
    private readonly Dictionary<IConcreteType, HashSet<ITypeParameter>> complete = [];
    private readonly HashSet<IConcreteType> acyclic = [];
    private int cuts;

    private enum DefaultPath
    {
        Acyclic,
        Unsettled,
        Returns,
    }

    public IReadOnlyList<ITypeParameter> ZeroNeeded(IConcreteType declaration)
    {
        var zeroes = new List<ITypeParameter>();
        AddInScope(declaration, Needed(declaration), zeroes);
        return zeroes;
    }

    public bool ReachesItself(IConcreteType declaration)
    {
        return !acyclic.Contains(declaration) && From(declaration, declaration, []) == DefaultPath.Returns;
    }

    private void AddInScope(IMemberType declared, HashSet<ITypeParameter> needed, List<ITypeParameter> zeroes)
    {
        if(declared.DeclaringType is IMemberType enclosing)
        {
            AddInScope(enclosing, needed, zeroes);
        }

        foreach(var parameter in declared.TypeParameters)
        {
            if(needed.Contains(parameter))
            {
                zeroes.Add(parameter);
            }
            else
            {
                zeroes.AddRange(needed.Where(candidate => ReferenceEquals(sources.PackOf(candidate), parameter)).OrderBy(element => element.Ordinal));
            }
        }
    }

    private HashSet<ITypeParameter> Needed(IConcreteType declaration)
    {
        if(complete.TryGetValue(declaration, out var known))
        {
            return known;
        }

        var needed = new HashSet<ITypeParameter>();
        if(!visiting.Add(declaration))
        {
            cuts++;
            return needed;
        }

        var before = cuts;
        foreach(var source in sources.ZeroSources(declaration))
        {
            Collect(source, needed);
        }

        _ = visiting.Remove(declaration);
        // Cutting a cycle short makes every answer on that path specific to its starting point.
        if(before == cuts)
        {
            complete.Add(declaration, needed);
        }

        return needed;
    }

    private void Collect(IMistType held, HashSet<ITypeParameter> needed)
    {
        if(held is ITypeParameter parameter)
        {
            _ = needed.Add(parameter);
        }
        else if(held is IRefinedType refined)
        {
            Collect(refined.BaseType, needed);
        }
        else if(sources.SpreadOperand(held) is { } operand)
        {
            Collect(operand, needed);
        }
        else if(PartsOf(held) is { } parts)
        {
            foreach(var part in parts)
            {
                Collect(part, needed);
            }
        }
        else if(DeclarationOf(held) is { } declaration)
        {
            if(held is IConstructedType construction)
            {
                var closing = sources.Closing(construction);
                foreach(var zero in Needed(declaration))
                {
                    Collect(closing.ArgumentFor(zero), needed);
                }
            }
            else if(declaration.DeclaringType is not null)
            {
                needed.UnionWith(Needed(declaration));
            }
        }
    }

    private DefaultPath From(IConcreteType declaration, IConcreteType target, HashSet<IConcreteType> visited)
    {
        var answer = ThroughAll(sources.ZeroSources(declaration), target, visited);
        if(answer == DefaultPath.Acyclic)
        {
            _ = acyclic.Add(declaration);
        }

        return answer;
    }

    private DefaultPath ThroughAll(IEnumerable<IMistType> types, IConcreteType target, HashSet<IConcreteType> visited)
    {
        var answer = DefaultPath.Acyclic;
        foreach(var held in types)
        {
            var next = Through(held, target, visited);
            if(next == DefaultPath.Returns)
            {
                return next;
            }

            answer = next == DefaultPath.Acyclic ? answer : next;
        }

        return answer;
    }

    private DefaultPath Through(IMistType held, IConcreteType target, HashSet<IConcreteType> visited)
    {
        if(held is IRefinedType refined)
        {
            return Through(refined.BaseType, target, visited);
        }

        if(PartsOf(held) is { } parts)
        {
            return ThroughAll(parts, target, visited);
        }

        if(DeclarationOf(held) is not { } declaration)
        {
            return DefaultPath.Acyclic;
        }

        var entered = Enter(declaration, target, visited);
        if(entered == DefaultPath.Returns || held is not IConstructedType construction)
        {
            return entered;
        }

        var closing = sources.Closing(construction);
        var arguments = ThroughAll(ZeroNeeded(declaration).Select(closing.ArgumentFor), target, visited);

        return arguments == DefaultPath.Acyclic ? entered : arguments;
    }

    private DefaultPath Enter(IConcreteType declaration, IConcreteType target, HashSet<IConcreteType> visited)
    {
        if(ReferenceEquals(declaration, target))
        {
            return DefaultPath.Returns;
        }

        if(acyclic.Contains(declaration))
        {
            return DefaultPath.Acyclic;
        }

        return visited.Add(declaration) ? From(declaration, target, visited) : DefaultPath.Unsettled;
    }

    private IReadOnlyList<IMistType>? PartsOf(IMistType held)
    {
        return (held as ITupleType ?? sources.NewtypeShape(held))?.ElementTypes ?? sources.PackElements(held);
    }

    private static IConcreteType? DeclarationOf(IMistType held)
    {
        return ((held as IConstructedType)?.Definition ?? held) as IConcreteType is { Modifiers.IsIntrinsic: false } declared ? declared : null;
    }
}