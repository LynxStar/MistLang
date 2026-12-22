using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// C# lets one accessor of a pair carry a modifier and a lone accessor none, so the member takes the
/// wider of its accessors' levels and only the narrower one is spelled. Protected beside internal has
/// no wider one, and the member is then <c>protected internal</c>. A C# struct declares no protected
/// member, so there a protected accessor is spelled internal, every use having been judged already.
/// </summary>
internal readonly record struct AccessorAccess(string Member, string Getter, string Setter)
{
    public static AccessorAccess Of(Property property, bool holder = false, StructType? self = null)
    {
        var declared = property.ImplementedClosing is null ? property.Modifiers.Accessibility : Accessibility.Public;
        return Of(declared, Kept(property.Getter), Kept(property.Setter), self ?? property.DeclaringType, holder);
    }

    public static AccessorAccess Of(Indexer indexer)
    {
        return Of(indexer.Modifiers.Accessibility, Kept(indexer.Getter), Kept(indexer.Setter), indexer.DeclaringType, holder: false);
    }

    public static Accessibility Level(PropertyAccessor accessor, Accessibility declared, MemberType? declaring)
    {
        return accessor.Accessibility switch
        {
            Accessibility.Public => declared,
            Accessibility.Protected when declaring is StructType => Accessibility.Internal,
            var narrowed => narrowed,
        };
    }

    private static AccessorAccess Of(Accessibility declared, PropertyAccessor? getter, PropertyAccessor? setter, MemberType? declaring, bool holder)
    {
        if((getter ?? setter) is not { } first || (setter ?? getter) is not { } second)
        {
            return new AccessorAccess(Spelled(declared), "", "");
        }

        var (read, write) = (reached(first), reached(second));

        if(Declarations.IsAtLeast(read, write))
        {
            return new AccessorAccess(Spelled(read), "", read == write ? "" : Spelled(write));
        }

        return Declarations.IsAtLeast(write, read)
            ? new AccessorAccess(Spelled(write), Spelled(read), "")
            : new AccessorAccess("protected internal ", read == Accessibility.Internal ? "internal " : "", write == Accessibility.Internal ? "internal " : "");

        Accessibility reached(PropertyAccessor accessor)
        {
            var level = Level(accessor, declared, declaring);
            return holder ? StaticHolders.Reach(level) : level;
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