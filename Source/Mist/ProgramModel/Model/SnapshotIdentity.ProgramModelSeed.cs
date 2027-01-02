using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Model;

internal interface ISnapshotFacts
{
    ITypeParameter? PackOf(ITypeParameter parameter);
    IMethod? MethodOf(ITypeParameter parameter);
    IMistType? OwnerOf(IMethod method);
}

internal static class SnapshotIdentity
{
    public static string Of(IMistType type, ISnapshotFacts facts)
    {
        return Within(type, null, facts);
    }

    public static string Method(IMethod method, ISnapshotFacts facts)
    {
        var name = method.Name;
        if(method is ICastOperator cast)
        {
            name = $"{cast.Name}->{Of(cast.TargetType, facts)}";
        }

        return Callable(facts.OwnerOf(method), name, method.TypeParameters.Count, method.Parameters, facts);
    }

    public static string Indexer(IIndexer indexer, IMistType? owner, ISnapshotFacts facts)
    {
        return Callable(owner, "Indexer", 0, indexer.Parameters, facts);
    }

    public static string Field(IField member, IMistType? owner, ISnapshotFacts facts)
    {
        return $"{Owner(owner, facts)}.field:{member.Name}";
    }

    public static string Property(IProperty member, IMistType? owner, ISnapshotFacts facts)
    {
        return $"{Owner(owner, facts)}.property:{member.Name}";
    }

    private static string Callable(IMistType? owner, string name, int arity, IReadOnlyList<IParameter> parameters, ISnapshotFacts facts)
    {
        return $"{Owner(owner, facts)}.{name}`{arity}({Signature(parameters, null, facts)})";
    }

    private static string Owner(IMistType? owner, ISnapshotFacts facts)
    {
        if(owner is IMistType declaring)
        {
            return Of(declaring, facts);
        }

        return "<local>";
    }

    private static string Within(IMistType type, IMethod? signatureOwner, ISnapshotFacts facts)
    {
        if(type is IConstructedType constructed)
        {
            var arguments = Each(constructed.TypeArguments, signatureOwner, facts);
            var enclosing = "";
            if(constructed.Enclosing is IConstructedType outer)
            {
                enclosing = Within(outer, signatureOwner, facts) + ".";
            }

            return $"{enclosing}{Within(constructed.Definition, signatureOwner, facts)}<{arguments}>";
        }

        if(type is IUnionType union)
        {
            return $"union({Each(union.Constituents, signatureOwner, facts)})";
        }

        if(type is ITupleType tuple)
        {
            return $"tuple({Each(tuple.ElementTypes, signatureOwner, facts)})";
        }

        if(type is IFunctionType function)
        {
            var inputs = Each(function.ParameterTypes, signatureOwner, facts);
            return $"function({inputs})->{Within(function.ReturnType, signatureOwner, facts)}:pure={function.IsPure}";
        }

        if(type is ITypeParameter parameter)
        {
            return Parameter(parameter, signatureOwner, facts);
        }

        return $"{Origin(type)}:{type.FullyQualifiedName}";
    }

    private static string Parameter(ITypeParameter parameter, IMethod? signatureOwner, ISnapshotFacts facts)
    {
        if(facts.PackOf(parameter) is ITypeParameter pack)
        {
            return $"{Within(pack, signatureOwner, facts)}[{parameter.Ordinal}]";
        }

        if(facts.MethodOf(parameter) is IMethod method)
        {
            if(ReferenceEquals(method, signatureOwner))
            {
                return $"!!{parameter.Ordinal}";
            }

            var owner = $"{Origin(parameter)}:<local>";
            if(facts.OwnerOf(method) is IMistType declaring)
            {
                owner = Of(declaring, facts);
            }

            var signature = Signature(method.Parameters, method, facts);
            return $"{owner}.{method.Name}`{method.TypeParameters.Count}({signature}):!!{parameter.Ordinal}:{parameter.Name}";
        }

        if(parameter.DeclaringType is IMistType declaringType)
        {
            return $"{Within(declaringType, signatureOwner, facts)}:!{parameter.Ordinal}:{parameter.Name}";
        }

        return $"{Origin(parameter)}:{parameter.FullyQualifiedName}";
    }

    private static string Origin(IMistType type)
    {
        return type.Assembly.ProjectPath ?? type.Assembly.Name;
    }

    private static string Each(IReadOnlyList<IMistType> types, IMethod? signatureOwner, ISnapshotFacts facts)
    {
        var identities = new List<string>(types.Count);
        for(var position = 0; position < types.Count; position++)
        {
            identities.Add(Within(types[position], signatureOwner, facts));
        }

        return string.Join(",", identities);
    }

    private static string Signature(IReadOnlyList<IParameter> parameters, IMethod? signatureOwner, ISnapshotFacts facts)
    {
        var identities = new List<string>(parameters.Count);
        for(var position = 0; position < parameters.Count; position++)
        {
            var parameter = parameters[position];
            identities.Add($"{parameter.Modifier}:{Within(parameter.Type, signatureOwner, facts)}");
        }

        return string.Join(",", identities);
    }
}