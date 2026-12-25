using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

/// <summary>
/// C# writes an interface's restatement of an inherited member as a private method named for the interface
/// it restates, <c>Ns.IBase.Member</c>, which is how one is told apart from an ordinary private method. The
/// restated slot lives on another interface, and a name and arity that do not pick out exactly one record
/// nothing. Neither does an interface Mist declares itself, whose members may or may not be built yet.
/// </summary>
internal static class NativeSlotOverrides
{
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = MetadataOnlyReflection.Justification)]
    public static void Project(AbstractType derived, Type clrType, AmbientTypeResolver resolver)
    {
        foreach(var method in clrType.GetMethods(BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            var dot = method.Name.LastIndexOf('.');

            if(!method.IsVirtual || dot <= 0)
            {
                continue;
            }

            var owner = Unconstructed(method.Name[..dot]);
            var name = method.Name[(dot + 1)..];
            var arity = method.GetParameters().Length;

            foreach(var inherited in clrType.GetInterfaces().Where(inherited => Spelled(inherited) == owner))
            {
                var resolved = resolver.Resolve(inherited, derived.Scope);

                if(((resolved as ConstructedType)?.Definition ?? resolved) is AbstractType { Assembly.HasMistSource: false } restated
                    && restated.MethodsList.Where(slot => slot.Name == name && slot.ParametersList.Count == arity && !slot.Modifiers.IsStatic).ToList() is [var slot])
                {
                    derived.NativeSlotOverridesList.Add((slot, method.IsAbstract));
                }
            }
        }

        ProjectSetters(derived, clrType, resolver);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = MetadataOnlyReflection.Justification)]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = MetadataOnlyReflection.Justification)]
    private static void ProjectSetters(AbstractType derived, Type clrType, AmbientTypeResolver resolver)
    {
        foreach(var property in clrType.GetProperties(BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            if(property.SetMethod is not { IsVirtual: true } setter || IndexerProjector.IsIndexer(property) is not { } isIndexer)
            {
                continue;
            }

            foreach(var (owner, accessor) in NativeMethodImplementations.Implemented(setter, resolver.MetadataRows))
            {
                if(clrType.GetInterfaces().FirstOrDefault(inherited => ClrSignatureKey.Of(inherited) == owner) is not { } inherited
                    || inherited.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                        .FirstOrDefault(restated => restated.SetMethod?.Name == accessor && (!isIndexer || SameIndex(restated, property))) is not { } declared)
                {
                    continue;
                }

                var closing = resolver.Resolve(inherited, derived.Scope);

                if(((closing as ConstructedType)?.Definition ?? closing) is not AbstractType { Assembly.HasMistSource: false } restated)
                {
                    continue;
                }

                if(isIndexer)
                {
                    if(Declared(restated, inherited, declared, resolver) is { } indexer)
                    {
                        derived.NativeIndexerSetterOverridesList.Add((closing, indexer, setter.IsAbstract));
                    }
                }
                else if(restated.PropertiesList.Find(slot => slot.Name == declared.Name && !slot.Modifiers.IsStatic) is { } slot)
                {
                    derived.NativeSetterOverridesList.Add((closing, slot, setter.IsAbstract));
                }
            }
        }
    }

    private static bool SameIndex(PropertyInfo restated, PropertyInfo property)
    {
        return IndexerProjector.IsIndexer(restated) == true
            && restated.GetIndexParameters().Select(parameter => ClrSignatureKey.Of(parameter.ParameterType))
                .SequenceEqual(property.GetIndexParameters().Select(parameter => ClrSignatureKey.Of(parameter.ParameterType)));
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = MetadataOnlyReflection.Justification)]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = MetadataOnlyReflection.Justification)]
    private static Indexer? Declared(AbstractType owner, Type clrOwner, PropertyInfo closed, AmbientTypeResolver resolver)
    {
        var definition = clrOwner.IsGenericType ? clrOwner.GetGenericTypeDefinition() : clrOwner;
        var open = definition.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .First(property => property.MetadataToken == closed.MetadataToken);

        return ParameterProjector.Project(open.GetIndexParameters(), owner.Scope, resolver) is { } parameters
            ? owner.IndexersList.Find(slot => slot.ParametersList.Select(each => (each.Type.FullyQualifiedName, each.Modifier))
                .SequenceEqual(parameters.Select(each => (each.Type.FullyQualifiedName, each.Modifier))))
            : null;
    }

    private static string Spelled(Type type)
    {
        var definition = type.IsGenericType ? type.GetGenericTypeDefinition() : type;
        var name = definition.FullName ?? definition.Name;
        var tick = name.IndexOf('`', StringComparison.Ordinal);

        return (tick < 0 ? name : name[..tick]).Replace('+', '.');
    }

    private static string Unconstructed(string spelled)
    {
        var open = spelled.IndexOf('<', StringComparison.Ordinal);

        return open < 0 ? spelled : spelled[..open];
    }
}