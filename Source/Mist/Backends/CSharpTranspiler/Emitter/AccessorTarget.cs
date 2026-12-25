using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The type an UnsafeAccessor is declared against, and the parameters its <see cref="AccessorHolder"/> takes. A type
/// around it that is emitted per instantiation (<see cref="UnionSpecialization"/>) is closed in C# and leaves the
/// holder no parameter, while the levels C# still declares generic keep theirs. A variadic level is a C# type per width,
/// so its holder is declared under the widths the reached type is closed at (<see cref="Widths"/>), whatever
/// specialization the caller is written in, and named by them.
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

    public static IReadOnlyList<(MemberType Type, IReadOnlyList<int> Widths)> Widths(MemberType declaring, IMistType owner)
    {
        var levels = new List<(MemberType, IReadOnlyList<int>)>();

        for(var level = TypeNameEmitter.Closed(owner is ConstructedType ? owner : Itself(declaring)) as ConstructedType; level is not null; level = level.Enclosing)
        {
            if(level.Definition is not MemberType definition || Monomorph.PacksOf(definition).Count == 0)
            {
                continue;
            }

            var widths = definition.TypeParametersList.Zip(level.TypeArguments).Where(pair => pair.First.IsPack)
                .Select(pair => MonomorphReference.Width(pair.Second)).ToList();

            if(widths.Contains(null))
            {
                return [];
            }

            levels.Insert(0, (definition, [.. widths.OfType<int>()]));
        }

        return levels;
    }

    public static IDisposable? Enter(IReadOnlyList<(MemberType Type, IReadOnlyList<int> Widths)> widths)
    {
        return widths.Count == 0 ? null : Monomorph.EnterApart(widths);
    }

    public static string Suffix(IReadOnlyList<(MemberType Type, IReadOnlyList<int> Widths)> widths)
    {
        return string.Concat(widths.SelectMany(level => level.Widths).Select(width => $"_{width}"));
    }

    public static IReadOnlyList<TypeParameter> Parameters(MemberType declaring, ConstructedType? target, IReadOnlyList<(MemberType Type, IReadOnlyList<int> Widths)> widths)
    {
        using var specialized = Enter(widths);
        return [.. Parameters(declaring, target).SelectMany(parameter => widths.Count > 0 && parameter.IsPack ? MonomorphReference.Elements(parameter)?.Cast<TypeParameter>() ?? [parameter] : [parameter])];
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
        return enclosing.Concat(arguments.SelectMany((argument, ordinal) => declaring.TypeParametersList.ElementAtOrDefault(ordinal) is { IsPack: true }
                && MonomorphReference.Elements(TypeNameEmitter.Closed(argument)) is { } elements
                ? elements.Select(TypeNameEmitter.Emit) : [TypeNameEmitter.EmitArgument(declaring, ordinal, argument)]))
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

    internal static ConstructedType Opened(ConstructedType level)
    {
        var enclosing = level.Enclosing is { } parent ? Opened(parent) : null;
        return new ConstructedType(level.Definition, IsNamed(level) ? level.TypeArguments : ((MemberType)level.Definition).TypeParametersList, enclosing);
    }
}