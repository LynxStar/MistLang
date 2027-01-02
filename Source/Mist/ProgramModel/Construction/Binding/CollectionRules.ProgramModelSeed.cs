using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

public interface IAddGroup
{
    IReadOnlyList<IMethod> Methods { get; }
    IMistType? Owner(IMethod method);
    IMistType Substitute(IMethod method, IMistType item);
}

public interface ICollectionFacts
{
    string EnumerableName { get; }
    string SpanName { get; }
    string ReadOnlySpanName { get; }
    IMistType? Inner(IMistType entity);
    IMistType? ArrayElement(IMistType entity);
    IMistType? Yielded(IMistType entity);
    IAddGroup? InstanceAdd(IMistType entity, IConcreteType definition);
    bool Implicit(IMistType source, IMistType target);
    bool Identity(IMistType left, IMistType right);
}

public static class CollectionRules
{
    private static bool ArrayInterface(string name, ICollectionFacts facts)
    {
        return name == facts.EnumerableName
            || name == "System.Collections.Generic.IReadOnlyCollection<>"
            || name == "System.Collections.Generic.IReadOnlyList<>"
            || name == "System.Collections.Generic.ICollection<>"
            || name == "System.Collections.Generic.IList<>";
    }

    public static IMistType? ElementOf(IMistType entity, ICollectionFacts facts)
    {
        if(entity is ITypeAlias alias && alias.AliasedType is IMistType aliased)
        {
            return ElementOf(aliased, facts);
        }

        if(facts.Inner(entity) is IMistType present)
        {
            return ElementOf(present, facts);
        }

        if(facts.ArrayElement(entity) is IMistType element)
        {
            return element;
        }

        if(entity is IConstructedType closed && closed.TypeArguments.Count > 0
            && (SpanKind(entity, facts) > 0 || ArrayInterface(closed.Definition.FullyQualifiedName, facts)))
        {
            return closed.TypeArguments[0];
        }

        if(facts.Yielded(entity) is IMistType yielded && Fills(entity, yielded, facts))
        {
            return yielded;
        }

        return null;
    }

    public static bool IsHandedWhole(IMistType argument, ICollectionFacts facts)
    {
        return facts.Yielded(argument) is not null;
    }

    private static bool Constructible(IConcreteType concrete)
    {
        if(concrete is IStructType || concrete.Constructors.Count == 0)
        {
            return true;
        }

        foreach(var ctor in concrete.Constructors)
        {
            if(ctor.Parameters.Count == 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool Fills(IMistType entity, IMistType element, ICollectionFacts facts)
    {
        var definition = entity;
        if(entity is IConstructedType closed)
        {
            definition = closed.Definition;
        }

        if(definition is IConcreteType concrete && Constructible(concrete)
            && facts.InstanceAdd(entity, concrete) is IAddGroup group)
        {
            foreach(var method in group.Methods)
            {
                if(group.Owner(method) is IConcreteType && method.Parameters.Count == 1 && !method.Parameters[0].Modifier.IsRef)
                {
                    var accepts = group.Substitute(method, method.Parameters[0].Type);
                    if(ReferenceEquals(accepts, element) || facts.Implicit(element, accepts))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static IMistType Present(IMistType entity, ICollectionFacts facts)
    {
        var plain = entity;
        if(entity is ITypeAlias alias && alias.AliasedType is IMistType aliased)
        {
            plain = aliased;
        }

        return facts.Inner(plain) ?? plain;
    }

    private static int SpanKind(IMistType entity, ICollectionFacts facts)
    {
        if(entity is IConstructedType closed)
        {
            var name = closed.Definition.FullyQualifiedName;
            if(name == facts.ReadOnlySpanName)
            {
                return 2;
            }

            if(name == facts.SpanName)
            {
                return 1;
            }
        }

        return 0;
    }

    private static bool ArrayLike(IMistType entity, ICollectionFacts facts)
    {
        return facts.ArrayElement(entity) is not null
            || (entity is IConstructedType closed && ArrayInterface(closed.Definition.FullyQualifiedName, facts));
    }

    private static bool Better(IMistType left, IMistType right, ICollectionFacts facts)
    {
        var a = Present(left, facts);
        var b = Present(right, facts);
        var first = SpanKind(a, facts);
        var second = SpanKind(b, facts);
        if(first == 0 && second == 0)
        {
            return facts.Implicit(a, b) && !facts.Implicit(b, a);
        }

        return ElementOf(left, facts) is IMistType x && ElementOf(right, facts) is IMistType y && facts.Identity(x, y)
            && ((first == 2 && second == 1) || (first > 0 && second == 0 && ArrayLike(b, facts)));
    }

    public static int Compare(IMistType left, IMistType right, ICollectionFacts facts)
    {
        if(Better(left, right, facts))
        {
            return -1;
        }

        if(Better(right, left, facts))
        {
            return 1;
        }

        return 0;
    }
}