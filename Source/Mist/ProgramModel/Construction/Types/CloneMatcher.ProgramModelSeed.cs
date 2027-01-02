using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Types;

public interface ICloneFacts
{
    object? Parent(object scope);
    bool IsCloneScope(object scope);
    IMistType Source(object scope);
    IMistType? Target(object scope);
    IReadOnlyList<IMistType>? Pattern(object scope);
    IReadOnlyList<IMistType> Parameters(IMistType clone);
    bool IsParameter(IMistType entity);
    IConstructedType? Construction(IMistType entity);
    IUnionType? Union(IMistType entity);
    INamedTupleType? Named(IMistType entity);
    ITupleType? Tuple(IMistType entity);
    IFunctionType? Signature(IMistType entity);
    IReadOnlyList<IMistType>? PackElements(IMistType entity);
    IMistType Domain(IMistType pack);
    IMistType Construct(object interner, IMistType definition, IReadOnlyList<IMistType> arguments, IMistType? enclosing);
    IMistType MakeUnion(object interner, IReadOnlyList<IMistType> parts);
    IMistType NameTuple(IMistType underlying, INamedTupleType original);
    IMistType MakeTuple(object interner, IReadOnlyList<IMistType> elements);
    IMistType MakeFunction(object interner, IReadOnlyList<IMistType> inputs, IMistType result, bool isPure);
    IMistType Lift(object interner, IMistType domain, IReadOnlyList<IMistType> elements);
}

internal readonly struct CloneBinding
{
    public IMistType? Argument { get; }
    public bool IsRepeated { get; }

    public CloneBinding(IMistType? argument, bool repeated)
    {
        Argument = argument;
        IsRepeated = repeated;
    }

    public CloneBinding Repeated()
    {
        return new CloneBinding(Argument, true);
    }
}

public sealed class CloneMatcher
{
    private readonly ICloneFacts facts;
    private readonly Func<IMistType, IMistType, bool> same;

    public CloneMatcher(ICloneFacts facts)
    {
        this.facts = facts;
        same = Same;
    }

    public IMistType? Rename(object scope, IMistType definition, IReadOnlyList<IMistType> arguments, object interner)
    {
        var reached = scope;
        while(reached is not null)
        {
            if(facts.IsCloneScope(reached))
            {
                if(facts.Target(reached) is IMistType clone && facts.Pattern(reached) is IReadOnlyList<IMistType> pattern
                    && ReferenceEquals(facts.Source(reached), definition))
                {
                    return Match(clone, pattern, arguments, interner);
                }

                return null;
            }

            reached = facts.Parent(reached);
        }

        return null;
    }

    private IMistType? Match(IMistType clone, IReadOnlyList<IMistType> pattern, IReadOnlyList<IMistType> arguments, object interner)
    {
        if(pattern.Count != arguments.Count)
        {
            return null;
        }

        var parameters = facts.Parameters(clone);
        var bindings = new List<CloneBinding>(parameters.Count);
        for(var i = 0; i < parameters.Count; i++)
        {
            bindings.Add(new CloneBinding(null, false));
        }

        if(!AllMatch(pattern, arguments, parameters, bindings))
        {
            return null;
        }

        if(parameters.Count == 0)
        {
            return clone;
        }

        var closing = new List<IMistType>(parameters.Count);
        for(var i = 0; i < parameters.Count; i++)
        {
            var binding = bindings[i];
            if(binding.Argument is IMistType argument)
            {
                if(binding.IsRepeated)
                {
                    closing.Add(Normalize(argument, interner));
                }
                else
                {
                    closing.Add(argument);
                }
            }
            else
            {
                closing.Add(parameters[i]);
            }
        }

        return facts.Construct(interner, clone, closing, null);
    }

    private bool AllMatch(IReadOnlyList<IMistType> pattern, IReadOnlyList<IMistType> arguments,
        IReadOnlyList<IMistType> parameters, List<CloneBinding> bindings)
    {
        if(pattern.Count != arguments.Count)
        {
            return false;
        }

        for(var i = 0; i < pattern.Count; i++)
        {
            if(!Matches(pattern[i], arguments[i], parameters, bindings))
            {
                return false;
            }
        }

        return true;
    }

    private bool Matches(IMistType expected, IMistType actual, IReadOnlyList<IMistType> parameters, List<CloneBinding> bindings)
    {
        if(facts.IsParameter(expected))
        {
            for(var i = 0; i < parameters.Count; i++)
            {
                if(ReferenceEquals(expected, parameters[i]))
                {
                    var binding = bindings[i];
                    if(binding.Argument is IMistType first)
                    {
                        if(!Same(first, actual))
                        {
                            return false;
                        }

                        bindings[i] = binding.Repeated();
                    }
                    else
                    {
                        bindings[i] = new CloneBinding(actual, false);
                    }

                    return true;
                }
            }
        }

        if(facts.Construction(expected) is IConstructedType a && facts.Construction(actual) is IConstructedType b)
        {
            return ReferenceEquals(a.Definition, b.Definition)
                && AllMatch(a.TypeArguments, b.TypeArguments, parameters, bindings);
        }

        return Same(expected, actual);
    }

    public bool Same(IMistType left, IMistType right)
    {
        if(ReferenceEquals(left, right))
        {
            return true;
        }

        if(left is IUnionType || right is IUnionType)
        {
            var first = Constituents(left);
            var second = Constituents(right);
            return TypePairing.CoveredBy(first, second, same, false)
                && TypePairing.CoveredBy(second, first, same, false);
        }

        if(facts.IsParameter(left) || facts.IsParameter(right))
        {
            return false;
        }

        if(facts.Construction(left) is IConstructedType a && facts.Construction(right) is IConstructedType b)
        {
            return ReferenceEquals(a.Definition, b.Definition)
                && TypePairing.Construction(a, b, same, null, true);
        }

        if(left is ITupleType tuple && right is ITupleType other)
        {
            return TypePairing.Tuple(tuple, other, same);
        }

        if(left is IFunctionType f && right is IFunctionType g)
        {
            return f.IsPure == g.IsPure && TypePairing.Signature(f, g, same, true);
        }

        if(facts.PackElements(left) is IReadOnlyList<IMistType> x && facts.PackElements(right) is IReadOnlyList<IMistType> y)
        {
            return Same(facts.Domain(left), facts.Domain(right)) && TypePairing.Pack(x, y, same);
        }

        return StringComparer.Ordinal.Equals(left.FullyQualifiedName, right.FullyQualifiedName);
    }

    private static IReadOnlyList<IMistType> Constituents(IMistType entity)
    {
        if(entity is IUnionType union)
        {
            return union.Constituents;
        }

        return [entity];
    }

    private IMistType Normalize(IMistType entity, object interner)
    {
        if(facts.Union(entity) is IUnionType union)
        {
            return NormalizeUnion(union, interner);
        }

        if(facts.Construction(entity) is IConstructedType constructed)
        {
            var arguments = NormalizeParts(constructed.TypeArguments, interner);
            IMistType? enclosing = null;
            if(constructed.Enclosing is IConstructedType owner)
            {
                enclosing = Normalize(owner, interner);
            }

            if(!ReferenceEquals(arguments, constructed.TypeArguments) || !ReferenceEquals(enclosing, constructed.Enclosing))
            {
                return facts.Construct(interner, constructed.Definition, arguments, enclosing);
            }
        }
        else if(facts.Named(entity) is INamedTupleType named)
        {
            var underlying = Normalize(named.Underlying, interner);
            if(!ReferenceEquals(underlying, named.Underlying))
            {
                return facts.NameTuple(underlying, named);
            }
        }
        else if(facts.Tuple(entity) is ITupleType tuple)
        {
            var elements = NormalizeParts(tuple.ElementTypes, interner);
            if(!ReferenceEquals(elements, tuple.ElementTypes))
            {
                return facts.MakeTuple(interner, elements);
            }
        }
        else if(facts.Signature(entity) is IFunctionType signature)
        {
            var inputs = NormalizeParts(signature.ParameterTypes, interner);
            var result = Normalize(signature.ReturnType, interner);
            if(!ReferenceEquals(inputs, signature.ParameterTypes) || !ReferenceEquals(result, signature.ReturnType))
            {
                return facts.MakeFunction(interner, inputs, result, signature.IsPure);
            }
        }
        else if(facts.PackElements(entity) is IReadOnlyList<IMistType> packed)
        {
            var normalized = NormalizeParts(packed, interner);
            if(!ReferenceEquals(normalized, packed))
            {
                return facts.Lift(interner, facts.Domain(entity), normalized);
            }
        }

        return entity;
    }

    private IReadOnlyList<IMistType> NormalizeParts(IReadOnlyList<IMistType> parts, object interner)
    {
        List<IMistType>? changed = null;
        for(var i = 0; i < parts.Count; i++)
        {
            var part = Normalize(parts[i], interner);
            if(!ReferenceEquals(part, parts[i]))
            {
                changed ??= new List<IMistType>(parts);
                changed[i] = part;
            }
        }

        return changed ?? parts;
    }

    private IMistType NormalizeUnion(IUnionType union, object interner)
    {
        var parts = NormalizeParts(union.Constituents, interner);
        var distinct = new List<IMistType>(parts.Count);
        for(var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            var index = 0;
            while(index < distinct.Count && !Same(distinct[index], part))
            {
                index++;
            }

            if(index == distinct.Count)
            {
                distinct.Add(part);
            }
            else if(facts.Named(distinct[index]) is INamedTupleType named && !SameNames(named, part))
            {
                distinct[index] = named.Underlying;
            }
        }

        if(distinct.Count == parts.Count && ReferenceEquals(parts, union.Constituents))
        {
            return union;
        }

        return facts.MakeUnion(interner, distinct);
    }

    private bool SameNames(INamedTupleType named, IMistType part)
    {
        if(facts.Named(part) is INamedTupleType other && named.ElementNames.Count == other.ElementNames.Count)
        {
            for(var i = 0; i < named.ElementNames.Count; i++)
            {
                if(!StringComparer.Ordinal.Equals(named.ElementNames[i], other.ElementNames[i]))
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }
}