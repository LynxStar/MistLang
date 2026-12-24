using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// C# lets one accessor of a pair carry a modifier and a lone accessor none, so the member takes the
/// wider of its accessors' levels and only the narrower one is spelled. Protected beside internal has
/// no wider one, and the member is then <c>protected internal</c>, which no struct reaches because
/// <see cref="StructAccessibility"/> leaves it no protected level.
/// </summary>
internal readonly record struct AccessorAccess(string Member, string Getter, string Setter)
{
    public static AccessorAccess Of(Property property, bool holder = false, StructType? self = null)
    {
        var declared = property.ImplementedClosing is null ? property.Modifiers.Accessibility : MemberAccessibility.Widest(property, self ?? property.DeclaringType!);
        return Of(declared, Kept(property.Getter), Kept(property.Setter), self ?? property.DeclaringType, holder, property,
            ReadonlySetters.SettableByAncestors(property, self) ? property.Setter : null);
    }

    public static AccessorAccess Of(Indexer indexer)
    {
        return Of(indexer.Modifiers.Accessibility, Kept(indexer.Getter), Kept(indexer.Setter), indexer.DeclaringType, holder: false, indexer);
    }

    public static Accessibility Level(PropertyAccessor accessor, Accessibility declared, MemberType? declaring, object member)
    {
        return MemberAccessibility.Of(accessor.Accessibility == Accessibility.Public ? declared : accessor.Accessibility, declaring, member);
    }

    private static AccessorAccess Of(Accessibility declared, PropertyAccessor? getter, PropertyAccessor? setter, MemberType? declaring, bool holder, object member,
        PropertyAccessor? assemblyOnly = null)
    {
        if((getter ?? setter) is not { } first || (setter ?? getter) is not { } second)
        {
            return new AccessorAccess(MemberAccessibility.Spell(UnionSpecialization.StorageAccessibility(member, MemberAccessibility.Of(declared, declaring, member)), declaring, member), "", "");
        }

        var (read, write) = (reached(first), reached(second));

        if(Declarations.IsAtLeast(read, write))
        {
            return paired(read, "", read == write ? "" : Spelled(write));
        }

        return Declarations.IsAtLeast(write, read)
            ? paired(write, Spelled(read), "")
            : new AccessorAccess("protected internal ", read == Accessibility.Internal ? "internal " : "", write == Accessibility.Internal ? "internal " : "");

        AccessorAccess paired(Accessibility widest, string getting, string setting)
        {
            var spelled = MemberAccessibility.Spell(widest, declaring, member);
            return spelled == Spelled(Accessibility.Private) ? new AccessorAccess(spelled, "", "") : new AccessorAccess(spelled, getting, setting);
        }

        Accessibility reached(PropertyAccessor accessor)
        {
            var level = Level(accessor, declared, declaring, member);
            if(ReferenceEquals(accessor, assemblyOnly) && level == Accessibility.Public)
            {
                level = Accessibility.Internal;
            }

            return holder ? StaticHolders.Reach(level) : UnionSpecialization.StorageAccessibility(member, level);
        }
    }

    private static PropertyAccessor? Kept(PropertyAccessor? accessor)
    {
        return AsyncPromotion.IsPromoted(accessor) ? null : accessor;
    }

    private static string Spelled(Accessibility accessibility)
    {
        return MemberModifierEmitter.Spell(accessibility);
    }
}