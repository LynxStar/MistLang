using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Members;

internal interface IAttributeNames
{
    TypeResult? Probe(string name);
}

internal interface IAttributeTypes : IAttributeNames
{
    IMistType Failed { get; }

    IMistType Unresolved(string name);

    void Record(IMistType definition);

    IMistType Expand(ITypeAlias alias);

    IMistType Construct(IMistType definition, TypeArgumentListNode arguments);

    bool RefuseOpen(IMistType found);
}

internal static class AttributeLookup
{
    public static IMistType Resolve(AttributeNode node, IMistType? verified, IAttributeTypes types, ITypeReading reading)
    {
        var found = Closed(node, verified, types, reading);
        if(types.RefuseOpen(found))
        {
            return types.Failed;
        }

        return found;
    }

    private static IMistType Closed(AttributeNode node, IMistType? verified, IAttributeTypes types, ITypeReading reading)
    {
        if((verified ?? Find(node, true, types, reading)) is IMistType definition)
        {
            types.Record(definition);
            if(definition is ITypeAlias alias)
            {
                return types.Expand(alias);
            }

            if(node.TypeArgs is TypeArgumentListNode arguments)
            {
                return types.Construct(definition, arguments);
            }

            return definition;
        }

        return types.Unresolved(NameOf(node, ""));
    }

    public static IMistType? Find(AttributeNode node, bool allowFallback, IAttributeNames names, ITypeReading reading)
    {
        var written = names.Probe(NameOf(node, ""));
        var suffixed = names.Probe(NameOf(node, "Attribute"));
        var writtenIsValue = IsDependentValue(written, reading);
        var writtenType = TypeOf(written, reading);
        if(DerivesFromAttribute(writtenType))
        {
            return writtenType;
        }

        var suffixedType = TypeOf(suffixed, reading);
        if(DerivesFromAttribute(suffixedType))
        {
            return suffixedType;
        }

        if(!allowFallback || writtenIsValue)
        {
            return null;
        }

        if(writtenType is IMistType fallback)
        {
            return fallback;
        }

        return suffixedType;
    }

    public static bool IsDependentValue(TypeResult? found, ITypeReading reading)
    {
        if(found is TypeResult result)
        {
            return (result.ClosedParameter is ITypeParameter closed && IsValue(closed, reading))
                || (result.Type is ITypeParameter parameter && IsValue(parameter, reading));
        }

        return false;
    }

    public static bool DerivesFromAttribute(IMistType? subject)
    {
        var visited = new HashSet<IMistType>();
        var current = subject;
        while(current is IMistType reached && visited.Add(reached))
        {
            if(reached is IClassType declared)
            {
                if(declared.FullyQualifiedName == "System.Attribute")
                {
                    return true;
                }

                current = declared.BaseType;
            }
            else if(reached is ITypeAlias alias)
            {
                current = alias.AliasedType;
            }
            else if(reached is IConstructedType constructed)
            {
                current = constructed.Definition;
            }
            else
            {
                return false;
            }
        }

        return false;
    }

    private static IMistType? TypeOf(TypeResult? found, ITypeReading reading)
    {
        if(found is TypeResult result && !IsDependentValue(result, reading))
        {
            return result.Type;
        }

        return null;
    }

    private static bool IsValue(ITypeParameter parameter, ITypeReading reading)
    {
        return reading.IsDependent(parameter) && reading.PackKindOf(parameter) == TypePackKind.None;
    }

    private static string NameOf(AttributeNode node, string suffix)
    {
        var name = QualifiedNameHelper.Build(node.Name) + suffix;
        if(node.TypeArgs is TypeArgumentListNode arguments)
        {
            return ScopeResolver.BuildArityName(name, 1 + arguments.TypeArguments.Length);
        }

        return name;
    }
}