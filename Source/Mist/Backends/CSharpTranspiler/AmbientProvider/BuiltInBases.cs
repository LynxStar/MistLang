using System.Diagnostics.CodeAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

internal static class BuiltInBases
{
    private static readonly string[] VectorInterfaces =
        ["IList`1", "ICollection`1", "IEnumerable`1", "IReadOnlyList`1", "IReadOnlyCollection`1"];

    public static void Attach(IEnumerable<KeyValuePair<string, IMistType>> builtIns, Func<string, Type?> find, AmbientTypeResolver resolver)
    {
        foreach(var (clrName, type) in builtIns)
        {
            if(type is MemberType builtIn && clrName != "System.Void")
            {
                builtIn.ClrBases ??= new Lazy<IReadOnlyList<IMistType>>(() => find(clrName) is { } clrType ? Of(clrType, builtIn, find, resolver) : [ErrorType.Instance]);
            }
        }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = MetadataOnlyReflection.Justification)]
    private static List<IMistType> Of(Type clrType, MemberType builtIn, Func<string, Type?> find, AmbientTypeResolver resolver)
    {
        var bases = clrType.GetInterfaces().Where(contract => contract.IsVisible).ToList();
        if(clrType.BaseType is { } baseType)
        {
            bases.Add(baseType);
        }

        if(clrType.FullName == "System.Array")
        {
            bases.AddRange(VectorInterfaces.Select(name => find($"System.Collections.Generic.{name}")).OfType<Type>());
        }

        var declared = clrType.GetGenericArguments();
        var closing = declared.Length == builtIn.TypeParametersList.Count
            ? declared.Zip(builtIn.TypeParametersList).ToDictionary(pair => pair.First, MistType (pair) => pair.Second)
            : null;

        return bases.ConvertAll(IMistType (each) => closing is null && each is { IsGenericType: true, ContainsGenericParameters: true }
            ? resolver.Resolve(each.GetGenericTypeDefinition(), builtIn.Scope)
            : resolver.Resolve(each, builtIn.Scope, closing));
    }
}