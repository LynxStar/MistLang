using Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// The text C# makes of a ref struct, which cannot be boxed to be asked for it: it reads one only through an implicit
/// conversion the ref struct declares itself, never an inherited one. It takes the conversion to a string whatever else
/// is declared, in a hole next the one to a span of characters, and otherwise the one whose target every other target
/// converts to; closing a generic ref struct can declare one target twice, which leaves C# none to take. C# declares no
/// conversion to an interface or to <c>object</c>, so one Mist declares is not among them.
/// </summary>
internal static class RefStructText
{
    public static bool Joins(IMistType operand, TypeInterner? interner)
    {
        return !RefStructs.Is(operand) || Taken(Conversions(operand), interner) is not null;
    }

    public static ConversionFunction? InHole(IMistType held, TypeInterner? interner)
    {
        var conversions = Conversions(held);

        return conversions.Exists(function => IsString(function, interner)) ? Taken(conversions, interner)
            : conversions.Find(function => IsCharacters(function.Result, WellKnownTypes.ReadOnlySpan))
            ?? conversions.Find(function => IsCharacters(function.Result, WellKnownTypes.Span))
            ?? Taken(conversions, interner);
    }

    public static IReadOnlyList<ConversionFunction> Rivals(IMistType held)
    {
        return Boxable(Conversions(held));
    }

    public static bool IsCharacters(IMistType type)
    {
        return IsCharacters(type, WellKnownTypes.ReadOnlySpan) || IsCharacters(type, WellKnownTypes.Span);
    }

    private static ConversionFunction? Taken(List<ConversionFunction> conversions, TypeInterner? interner)
    {
        var candidates = Boxable(conversions);
        var strings = candidates.FindAll(function => IsString(function, interner));
        var best = strings.Count > 0 ? strings : candidates.FindAll(function => candidates.TrueForAll(other =>
            ReferenceEquals(other, function) || StandardConversion.Exists(EmittedType.Stored(other.Result, interner), EmittedType.Stored(function.Result, interner), interner)));

        return best is [var only] ? only : null;
    }

    private static List<ConversionFunction> Conversions(IMistType held)
    {
        return [.. ConversionRelation.DeclaredOn(Requirement.Unrefined(held))
            .Where(function => function.Operator.IsImplicit && ConversionRelation.IsIdentity(function.Parameter, Requirement.Unrefined(held)) && !IsRefused(function.Result))];
    }

    private static bool IsRefused(IMistType target)
    {
        var stored = EmittedType.Stored(target, interner: null);

        return EmittedType.IsRoot(stored) || EmittedType.Definition(stored) is AbstractType;
    }

    private static List<ConversionFunction> Boxable(List<ConversionFunction> conversions)
    {
        return conversions.FindAll(function => !RefStructs.Is(function.Result));
    }

    private static bool IsString(ConversionFunction function, TypeInterner? interner)
    {
        return EmittedType.Stored(function.Result, interner).FullyQualifiedName == WellKnownTypes.String.FullyQualifiedName;
    }

    private static bool IsCharacters(IMistType type, WellKnownType span)
    {
        return Requirement.Unrefined(type) is ConstructedType { Definition.FullyQualifiedName: var name, TypeArguments: [var element, ..] }
            && name == span.FullyQualifiedName
            && Requirement.Unrefined(element) is MistType { FullyQualifiedName: var held }
            && held == WellKnownTypes.Char.FullyQualifiedName;
    }
}