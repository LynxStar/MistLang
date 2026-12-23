using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The type an UnsafeAccessor is declared against, and the parameters its <see cref="AccessorHolder"/> takes. A type
/// around it that is emitted per instantiation (<see cref="UnionSpecialization"/>) is closed in C# and leaves the
/// holder no parameter, while the levels C# still declares generic keep theirs.
/// </summary>
internal static class AccessorTarget
{
    public static ConstructedType? WithinSpecialized(MemberType declaring, IMistType owner)
    {
        return TypeNameEmitter.Closed(owner is ConstructedType ? owner : Itself(declaring)) is ConstructedType closed
                && UnionSpecialization.NameOf(closed) is null && IsSpecialized(closed.Enclosing)
            ? Opened(closed) : null;
    }

    public static IMistType Itself(MemberType declaring)
    {
        var enclosing = declaring.DeclaringType is MemberType parent ? Itself(parent) as ConstructedType : null;
        return declaring.TypeParametersList.Count == 0 && enclosing is null
            ? declaring : new ConstructedType(declaring, declaring.TypeParametersList, enclosing);
    }

    public static IEnumerable<TypeParameter> Parameters(MemberType declaring, ConstructedType? target)
    {
        var enclosing = declaring.DeclaringType is MemberType parent ? Parameters(parent, target?.Enclosing) : [];
        return IsNamed(target) ? enclosing : enclosing.Concat(declaring.TypeParametersList).Concat(SlotLift.Synthesized(declaring));
    }

    public static IEnumerable<string> Arguments(MemberType declaring, ConstructedType? construction, ConstructedType? target)
    {
        var enclosing = declaring.DeclaringType is MemberType parent ? Arguments(parent, construction?.Enclosing, target?.Enclosing) : [];
        if(IsNamed(target))
        {
            return enclosing;
        }

        var arguments = construction?.TypeArguments ?? declaring.TypeParametersList;
        return enclosing.Concat(arguments.Select((argument, ordinal) => TypeNameEmitter.EmitArgument(declaring, ordinal, argument)))
            .Concat(SlotLift.Fillers([.. arguments], declaring.TypeParametersList).Select(TypeNameEmitter.Emit));
    }

    private static bool IsNamed(ConstructedType? level)
    {
        return level is not null && UnionSpecialization.NameOf(level) is not null;
    }

    private static bool IsSpecialized(ConstructedType? level)
    {
        return level is not null && (IsNamed(level) || IsSpecialized(level.Enclosing));
    }

    private static ConstructedType Opened(ConstructedType level)
    {
        var enclosing = level.Enclosing is { } parent ? Opened(parent) : null;
        return new ConstructedType(level.Definition, IsNamed(level) ? level.TypeArguments : ((MemberType)level.Definition).TypeParametersList, enclosing);
    }
}