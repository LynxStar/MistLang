using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Whether everyone who reaches a declaration also reaches the private and protected types it names. Two equal levels
/// do not settle that: each <c>protected</c> is measured from the type that declares it, so a nested class's protected
/// member goes out to derivations its enclosing class's protected type does not. A struct's protected member is the
/// exception, because the backend emits it no wider than the types it names.
/// </summary>
internal static class ExposureDomains
{
    public static bool Covers(IMistType exposed, ExposureSite by)
    {
        return by.Owner is null or TypeAlias || Covers(exposed, Levels(by.Owner, by.Declared).ToList());
    }

    public static bool IsConfinedByStruct(MistType type)
    {
        return Levels(type, declared: null).Any(IsStructProtected);
    }

    private static bool Covers(IMistType exposed, List<Level> levels)
    {
        if(exposed is TypeAlias { AliasedType: { } aliased })
        {
            return Covers(aliased, levels);
        }

        return Levels(exposed as DeclaredType, declared: null).All(site => levels.Exists(level => Confines(level, site)) || IsOpen(site))
            && (exposed is not ConstructedType { Enclosing: { } enclosing } || Covers(enclosing, levels))
            && Declarations.Parts(exposed).All(part => Covers(part, levels));
    }

    private static bool IsOpen(Level site)
    {
        return site.Within is null || site.Access is Accessibility.Public or Accessibility.Internal;
    }

    private static bool Confines(Level level, Level site)
    {
        if(IsStructProtected(site))
        {
            return level.Access is Accessibility.Private or Accessibility.Internal || IsStructProtected(level);
        }

        if(site.Within is not { } container || level.Within is not { } within)
        {
            return false;
        }

        return level.Access == Accessibility.Private || IsStructProtected(level)
            ? MemberAccess.Admits(within, assembly: null, site.Access, container)
            : (level.Access, site.Access) is (Accessibility.Protected, Accessibility.Protected) && MemberAccess.IsOrDerivesFrom(within, container);
    }

    private static bool IsStructProtected(Level level)
    {
        return level is { Access: Accessibility.Protected, Within: StructType };
    }

    private static IEnumerable<Level> Levels(MistType? type, Accessibility? declared)
    {
        if(declared is { } access)
        {
            yield return new Level(access, type);
        }

        for(var current = type; current is not null; current = current.DeclaringType)
        {
            yield return new Level(Declarations.ModifiersOf(current)?.Accessibility ?? Accessibility.Public, current.DeclaringType);
        }
    }

    private readonly record struct Level(Accessibility Access, MistType? Within);
}