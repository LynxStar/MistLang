using System.Globalization;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The names of the parameterized constructor constraint lowering. C# has only the parameterless
/// form, so <c>where T : new(int)</c> becomes a synthesized interface carrying a static abstract
/// factory, which the type closing the constraint implements and the generic body calls through.
/// <para>
/// A closing type must be declared in Mist: see
/// <see cref="BackendDiagnostics.ForeignConstructorConstraintClosure"/>.
/// </para>
/// <para>
/// THE MEMBER IS ONE OVERLOADED NAME rather than one name per signature, so a parameter carrying
/// both <c>new(int)</c> and <c>new(bool)</c> leaves C# to pick between them by argument type at each
/// <c>new T(...)</c>. Naming them apart would put that matching in this emitter, where two
/// constraints of equal arity cannot be told apart without reimplementing overload resolution. Only what a signature
/// holds and C# cannot spell, as the length of <c>new(int[3])</c>, is added to it (<see cref="ErasedSlots.Dropped"/>).
/// </para>
/// </summary>
internal static class ConstructorConstraintInterfaces
{
    public const string Namespace = "Mist.Emission.CSharp";

    /// <summary>
    /// Mangled so it cannot collide with a <c>New</c> the user declared on the same type.
    /// </summary>
    public const string MemberName = "__New";

    /// <summary>
    /// The signatures whose interface some emitted clause or base list names, by interface name. Recorded as
    /// <see cref="Closed"/> spells one rather than collected from the declared constraints: a constraint
    /// <see cref="ClosingWitnesses"/> factors names no interface, and its signature may name a type that only the
    /// declaring type can see.
    /// </summary>
    [ThreadStatic]
    private static SortedDictionary<string, IReadOnlyList<IMistType>>? named;

    public static void Reset()
    {
        named = null;
    }

    public static bool Used()
    {
        return named is not null;
    }

    public static void Emit(CSharpWriter writer)
    {
        writer.WriteLine($"namespace {Namespace};");

        foreach(var (name, signature) in named ?? [])
        {
            writer.WriteBlankLine();
            writer.WriteLine($"public interface {name}<{TypeParameters(signature)}>");
            using(writer.Block())
            {
                writer.WriteLine($"static abstract T {Member(signature)}({DeclaredParameters(signature)});");
            }
        }
    }

    public static string InterfaceName(IReadOnlyList<IMistType> signature)
    {
        var parts = signature.Select(Part).ToList();
        return DistinctNames.Of($"__IConstruct_{string.Join("_", parts)}{Dropped(signature)}", $"new({string.Join(",", parts)}){Dropped(signature)}");
    }

    public static string Member(IReadOnlyList<IMistType> signature)
    {
        return $"{MemberName}{Dropped(signature)}";
    }

    private static string Dropped(IReadOnlyList<IMistType> signature)
    {
        return ErasedSlots.Placed(signature.Select(ErasedSlots.Dropped)) is { Length: > 0 } dropped ? $"ǀ{OverloadNames.Encoded(dropped)}" : "";
    }

    /// <summary>
    /// The interface as a constraint or base-list entry, named through <see cref="TypeNames"/> because
    /// the closing type and the generic that constrains it may sit in any namespace and the emitted
    /// usings cover neither.
    /// </summary>
    public static string Closed(IReadOnlyList<IMistType> signature, IReadOnlyList<IMistType> closedSignature, string product)
    {
        var open = OpenPositions(signature).Select(i => TypeNameEmitter.Emit(closedSignature[i]));
        var name = InterfaceName(signature);
        named ??= new SortedDictionary<string, IReadOnlyList<IMistType>>(StringComparer.Ordinal);
        named[name] = signature;

        return $"{TypeNames.Of(Namespace, name)}<{string.Join(", ", open.Prepend(product))}>";
    }

    /// <summary>
    /// A position whose type names a type parameter is one of the interface's own parameters rather
    /// than part of its name, since no single interface declaration can spell a parameter that belongs
    /// to whichever generic constrains with it. It is named by its index rather than its type, so every
    /// generic's <c>new(A)</c> is one interface whatever it calls the parameter, and a closing type used
    /// by several appends it once.
    /// </summary>
    public static string TypeParameters(IReadOnlyList<IMistType> signature)
    {
        return string.Join(", ", OpenPositions(signature).Select(i => $"TArg{i}").Prepend("T"));
    }

    public static string DeclaredParameters(IReadOnlyList<IMistType> signature)
    {
        return string.Join(", ", signature.Select((type, i) =>
            $"{(IsOpen(type) ? $"TArg{i}" : TypeNameEmitter.Emit(type))} arg{i}"));
    }

    /// <summary>
    /// The parameter list of the synthesized factory, positional because a constraint names types
    /// without naming parameters.
    /// </summary>
    public static string Parameters(IReadOnlyList<IMistType> signature)
    {
        return string.Join(", ", signature.Select((type, i) => $"{TypeNameEmitter.EmitUnnamed(type)} arg{i}"));
    }

    public static string Arguments(IReadOnlyList<IMistType> signature)
    {
        return string.Join(", ", signature.Select((_, i) => $"arg{i}"));
    }

    /// <summary>
    /// What a closed position of the interface passes to a constructor written over its definition's own
    /// parameters, as <c>Crate(X held)</c> answers <c>new(int)</c> for <c>Crate of int</c>. C# cannot see
    /// that the closure fixed X to int, so the value is converted through object, which the constraint
    /// rule makes exact: it admits the constructor only when the closing substitution makes the types identical.
    /// </summary>
    public static string Arguments(ConstructorWitness witness)
    {
        var arguments = witness.Factory.Select((type, i) => witness.Constructor is { } constructor
            ? GenericReadonlyLoan.Lent(converted(type, i), constructor.ParametersList[i], constructor, witness.Declared[i])
            : converted(type, i));

        return string.Join(", ", OverloadNames.Marker(witness.Constructor) is { } marker
            ? arguments.Prepend(OverloadNames.MarkerArgument(marker))
            : arguments);

        string converted(IMistType type, int i)
        {
            return !ReferenceEquals(type, witness.Declared[i]) && (IsOpen(witness.Declared[i]) || AppliedSlotLifts.Erased(witness.Signature[i]) is not null)
                ? $"({TypeNameEmitter.Emit(witness.Declared[i])})(object)arg{i}"
                : $"arg{i}";
        }
    }

    private static string Part(IMistType type, int i)
    {
        return !IsOpen(type) ? Identifier(type)
            : ReferenceEquals(Erased(type), type) ? i.ToString(CultureInfo.InvariantCulture) : $"{i.ToString(CultureInfo.InvariantCulture)}b";
    }

    private static IEnumerable<int> OpenPositions(IReadOnlyList<IMistType> signature)
    {
        return Enumerable.Range(0, signature.Count).Where(i => IsOpen(signature[i]));
    }

    public static bool IsConfined(TypeParameter parameter)
    {
        return parameter.ConstraintsList.OfType<ConstructorConstraint>().Any(constraint => IsConfined(constraint.ParameterTypes));
    }

    public static bool IsConfined(IReadOnlyList<IMistType> signature)
    {
        return signature.Any(type => !NamesParameter(type) && !CarrierVisibility.IsPublic(Erased(type)));
    }

    /// <summary>
    /// A type nested in a generic and named inside it without that generic's arguments is open too. The interface stands
    /// outside the generic and cannot spell it. <see cref="IsConfined(IReadOnlyList{IMistType})"/> does not count it as
    /// open, because no interface can take a private one as an argument either.
    /// </summary>
    public static bool IsOpen(IMistType type)
    {
        return NamesParameter(type) || TypeParameterReach.Spelled(Erased(type)).Count > 0;
    }

    private static bool NamesParameter(IMistType type)
    {
        return TypeParameterReach.Collect(Erased(type)).Count > 0;
    }

    private static IMistType Erased(IMistType type)
    {
        return type is ConstructedType ? SlotLift.Erased(type) ?? type : type;
    }

    private static string Identifier(IMistType type)
    {
        using var unannotated = TypeNameEmitter.Oblivious();
        var spelled = TypeNameEmitter.Emit(type).Replace(TypeReference.Separator, '.');
        return OverloadNames.Encoded(string.Concat(spelled.Where(character => !TypeReference.IsMarker(character))));
    }
}