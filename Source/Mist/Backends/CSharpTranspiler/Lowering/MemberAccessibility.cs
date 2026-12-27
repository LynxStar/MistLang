using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The accessibility a member is written with. A generic emitted once per closing is internal at the top level where the
/// closing names a protected type, so C# refuses a member that names the copy and is reached through that protected type.
/// Such a member is written internal, which reaches every use Mist admits because a project is emitted into one assembly
/// with the projects it references. C# accepts only a public member as the implicit answer to an abstract, so the slot
/// bridges implement the slot explicitly for one that is confined. A member another copy of its type reaches is written
/// internal too (<see cref="CopyReach"/>). A member that fills a .NET slot keeps that slot's level.
/// </summary>
internal static class MemberAccessibility
{
    public static Accessibility Of(Accessibility declared, MemberType? owner, object member)
    {
        var access = StructAccessibility.Of(declared, owner, member);
        return IsConfined(access, owner, member) || IsReached(access, member) ? Accessibility.Internal : access;
    }

    public static string Spell(Accessibility access, MemberType? owner, object member)
    {
        return (access == Accessibility.Protected && owner is not null ? UnionCarriers.Narrowed(member, owner) : null) ?? MemberModifierEmitter.Spell(access);
    }

    /// <summary>
    /// The level of a member the backend writes beside the program's own, which the program gave none: the widest one the types
    /// in its signature admit. <see cref="NestedUnionDependencies"/> widens those types, so a call from outside the type reaches it.
    /// </summary>
    public static Accessibility Widest(object member, MemberType owner)
    {
        var named = NestedUnionDependencies.Written(member).ToList();
        return new[] { Accessibility.Public, Accessibility.Internal }.Where(access => named.TrueForAll(type => UnionSpecialization.Admits(type, access, owner)))
            .DefaultIfEmpty(Accessibility.Private).First();
    }

    public static bool Confines(Method answer, ConcreteType conformer)
    {
        return IsConfined(answer.Modifiers.Accessibility, Emitted(answer.DeclaringType, conformer), answer);
    }

    public static bool Confines(Property answer, ConcreteType conformer)
    {
        return IsConfined(answer.Modifiers.Accessibility, Emitted(answer.DeclaringType, conformer), answer);
    }

    public static bool Confines(Indexer answer, ConcreteType conformer)
    {
        return IsConfined(answer.Modifiers.Accessibility, Emitted(answer.DeclaringType, conformer), answer);
    }

    public static bool IsWithinProtected(MistType? type)
    {
        for(var holder = type; holder is not null; holder = holder.DeclaringType)
        {
            if(Declarations.ModifiersOf(holder)?.Accessibility == Accessibility.Protected)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsReached(Accessibility access, object member)
    {
        return access is Accessibility.Private or Accessibility.Protected && CopyReach.Crosses(member) && !EmissionNativeSlots.Fills(member);
    }

    private static MemberType? Emitted(MemberType? declaring, ConcreteType conformer)
    {
        return conformer is StructType ? conformer : declaring;
    }

    private static bool IsConfined(Accessibility access, MemberType? owner, object member)
    {
        if(owner is null || access is not (Accessibility.Public or Accessibility.Protected)
            || (access == Accessibility.Public && !IsWithinProtected(owner)) || EmissionNativeSlots.Fills(member))
        {
            return false;
        }

        var named = NestedUnionDependencies.Written(member).ToList();
        return named.Exists(type => !UnionSpecialization.Admits(type, access, owner))
            && named.TrueForAll(type => UnionSpecialization.Admits(type, Accessibility.Internal, owner));
    }
}