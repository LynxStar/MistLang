using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Resolution;

/// <summary>
/// The <c>Dispose</c> and <c>Reset</c> an <c>IEnumerator</c> conformer owes the .NET interfaces its
/// projection inherits: whether the conformer is given an adapter because nothing it emits holds the
/// signature, and which member .NET calls otherwise. One routine answers both so the adapter the backend
/// writes and the member a rule judges cannot disagree. <c>declared</c> is the conformer's own emitted
/// methods, a struct's flattened set included; any of them holds the signature whatever its accessibility,
/// a base class's only when public, and an explicit mapping onto the .NET interface takes the call first.
/// </summary>
internal static class ProjectedEnumeratorCallbacks
{
    public static IReadOnlyList<string> Names { get; } = ["Dispose", "Reset"];

    public static bool IsShaped(Method method, string name)
    {
        return method.Name == name && method is { ParametersList.Count: 0, TypeParametersList.Count: 0, Modifiers.IsStatic: false };
    }

    public static bool Synthesizes(ConcreteType conformer, IReadOnlyList<Method> declared, string name)
    {
        return !Emitted(conformer, declared).Any(method => IsShaped(method, name))
            && !Ancestors(conformer).Any(ancestor => ancestor.MethodsList.Exists(method => IsPublic(method) && IsShaped(method, name)));
    }

    public static Method? Answer(ConcreteType conformer, IReadOnlyList<Method> declared, string name)
    {
        if(Mapped(conformer, name) is { } mapped)
        {
            return mapped;
        }

        if(Synthesizes(conformer, declared, name))
        {
            return null;
        }

        if(Emitted(conformer, declared).FirstOrDefault(method => Implements(method, name)) is { } own)
        {
            return own;
        }

        if(conformer is StructType)
        {
            return null;
        }

        foreach(var ancestor in Ancestors(conformer))
        {
            if((Mapped(ancestor, name) ?? Emitted(ancestor, ancestor.MethodsList).FirstOrDefault(method => Implements(method, name))) is { } inherited)
            {
                return inherited;
            }
        }

        return null;
    }

    private static IEnumerable<Method> Emitted(ConcreteType type, IReadOnlyList<Method> declared)
    {
        return declared.Concat(DefaultMemberDuplication.For(type, declared).Select(entry => entry.Method));
    }

    private static bool Implements(Method method, string name)
    {
        return IsShaped(method, name) && OptionalUnion.IsVoid(method.ReturnType) && (IsPublic(method) || method.DeclaringType is AbstractType);
    }

    private static bool IsPublic(Method method)
    {
        return method.Modifiers.Accessibility == Accessibility.Public;
    }

    private static Method? Mapped(ConcreteType type, string name)
    {
        var owner = name == "Dispose" ? "System.IDisposable" : "System.Collections.IEnumerator";

        return type.ConformancesList.SelectMany(conformance => conformance.Mappings).OfType<MethodMapping>()
            .FirstOrDefault(mapping => mapping.TargetName == name && mapping.Source.ParametersList.Count == 0
                && Definition(mapping.Declarer).FullyQualifiedName == owner)?.Source;
    }

    private static IEnumerable<ConcreteType> Ancestors(ConcreteType type)
    {
        for(var current = Base(type); current is not null; current = Base(current))
        {
            yield return current;
        }
    }

    private static ConcreteType? Base(ConcreteType type)
    {
        return type.BaseType is { } baseType ? Definition(baseType) as ConcreteType : null;
    }

    private static IMistType Definition(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }
}