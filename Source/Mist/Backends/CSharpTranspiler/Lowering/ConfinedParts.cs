using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The protected types of .NET classes a generated declaration names. No access can widen one, and only classes that derive from
/// its .NET class can spell it, which may share no Mist base that could hold the declaration for all of them. The declaration is
/// written at the top level with a type parameter in place of each, and every use passes the type itself, so C# sees one type.
/// </summary>
internal static class ConfinedParts
{
    public static bool IsConfined(IMistType type)
    {
        for(var place = Definition(type) as MistType; place is DeclaredType { Assembly.Kind: MistAssemblyKind.Ambient, DeclaringType: not null }; place = place.DeclaringType)
        {
            if(Declarations.ModifiersOf(place)?.Accessibility == Accessibility.Protected)
            {
                return true;
            }
        }

        return false;
    }

    public static IReadOnlyList<IMistType> Of(IMistType type)
    {
        return [.. Named(type).Where(IsConfined).DistinctBy(part => part.FullyQualifiedName, StringComparer.Ordinal)];
    }

    public static bool IsPublicBeside(IMistType type)
    {
        return Named(type).All(part => IsConfined(part) || Declarations.ModifiersOf(Definition(part)) is null or { Accessibility: Accessibility.Public });
    }

    public static string Arguments(IReadOnlyList<IMistType> parts)
    {
        return parts.Count == 0 ? "" : $"<{string.Join(", ", parts.Select(TypeNameEmitter.Emit))}>";
    }

    public static string Constraints(IReadOnlyList<IMistType> parts, IEnumerable<IMistType>? required = null)
    {
        var demanded = required?.Where(type => Definition(type) is AbstractType).ToList() ?? [];
        return string.Concat(parts.Select(part => $" where {TypeNameEmitter.Emit(part)} : {string.Join(", ", bounds(part))}"));

        IEnumerable<string> bounds(IMistType part)
        {
            var native = Definition(part) as ConcreteType;
            var isBased = native is ClassType { BaseType: { } parent } && parent.FullyQualifiedName is not ("System.Object" or "System.MulticastDelegate")
                && CarrierVisibility.IsPublic(parent);
            return demanded.Where(type => native?.BaseAbstractTypes.Exists(answered => answered.FullyQualifiedName == type.FullyQualifiedName) == true)
                .Select(TypeNameEmitter.Emit).Prepend(isBased ? TypeNameEmitter.Emit(native!.BaseType!) : TypeNameEmitter.IsValueKind(part) ? "struct" : "class");
        }
    }

    private static IEnumerable<IMistType> Named(IMistType type)
    {
        type = BodyEmitter.Unaliased(type);
        var construction = type as ConstructedType;
        if(Definition(type) is DeclaredType declared)
        {
            yield return type;
            if(IsConfined(type))
            {
                yield break;
            }

            foreach(var part in ((IMistType?)construction?.Enclosing ?? declared.DeclaringType) is { } owner ? Named(owner) : [])
            {
                yield return part;
            }
        }

        foreach(var part in CarrierVisibility.Parts(type).SelectMany(Named))
        {
            yield return part;
        }
    }

    private static IMistType Definition(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }
}