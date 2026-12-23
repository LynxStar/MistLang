using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The ways a body reaches a <see cref="HiddenSlot"/> through a type parameter. A cast to the ancestor would box a struct
/// and lose what the member writes, so the slot is reached through a parameter only the ancestor bounds. Each is written
/// once, beside the members of the type whose bodies use it, over the ancestor's own type parameters. A reference is held
/// before the operands after it run, as C# holds it, since one of them may assign another to its location.
/// </summary>
internal sealed class HiddenSlotRelays
{
    private const string Self = "ǀSelf";
    private const string Receiver = "ǀreceiver";
    private const string HeldValue = "ǀheld";
    private const string Suspended = $"bool ǀbound, ref readonly {Self} {Receiver}, {Self} {HeldValue}";

    [ThreadStatic]
    private static HiddenSlotRelays? current;

    private static string Reached => $"(typeof({Self}).IsValueType ? ref {Unsafely}.AsRef(in {Receiver}) : ref {Unsafely}.AsRef(in {HeldValue}))";

    private static string Unsafely => TypeNames.Of("System.Runtime.CompilerServices.Unsafe");

    private readonly Dictionary<string, Holder> holders = new(StringComparer.Ordinal);

    public static IDisposable Enter()
    {
        var scope = new Scope(current);
        current = new HiddenSlotRelays();
        return scope;
    }

    public static string Held(IMistType closing)
    {
        return Reach(nameof(Held), "Held", closing, (_, name) =>
        [
            $"internal static ref {Self} {name}<{Self}>(ref {Self} {Receiver}, [{TypeNames.Attribute("System.Diagnostics.CodeAnalysis.UnscopedRef")}] out {Self} {HeldValue}) where {Self} : allows ref struct",
            "{",
            $"    {HeldValue} = typeof({Self}).IsValueType ? default! : {Receiver};",
            $"    if(typeof({Self}).IsValueType)",
            "    {",
            $"        return ref {Receiver};",
            "    }",
            $"    return ref {HeldValue};",
            "}",
        ]);
    }

    public static string View(Indexer slot, IMistType closing, DiagnosticBag diagnostics)
    {
        return Reach(slot, "Item", closing, (contract, name) =>
        {
            var (type, parameters, element) = Element(slot, diagnostics, Receiver);
            var accessors = slot.Modifiers.IsRef
                ? $"=> ref {element};"
                : $"{{ {(slot.Getter is null ? "" : $"get => {element}; ")}{(slot.Setter is null ? "" : $"set => {element} = value; ")}}}";
            return
            [
                $"internal static ref {name}ǀView<{Self}> {name}<{Self}>(ref {Self} {Receiver}) where {Self} : {contract} => ref {Unsafely}.As<{Self}, {name}ǀView<{Self}>>(ref {Receiver});",
                $"internal struct {name}ǀView<{Self}> where {Self} : {contract}",
                "{",
                $"    private {Self} {Receiver};",
                $"    public {type} this[{parameters}] {accessors}",
                "}",
            ];
        });
    }

    public static string Get(Indexer slot, IMistType closing, DiagnosticBag diagnostics)
    {
        return Reach(slot, "Get", closing, (contract, name) =>
        {
            var (_, parameters, element) = Element(slot, diagnostics, Reached);
            return [$"internal static {TypeNameEmitter.Emit(slot.Type)} {name}<{Self}>({Suspended}, {parameters}) where {Self} : {contract} => {element};"];
        });
    }

    public static string Set(Indexer slot, IMistType closing, DiagnosticBag diagnostics)
    {
        return Reach(slot, "Set", closing, (contract, name) =>
        {
            var (_, parameters, element) = Element(slot, diagnostics, Reached);
            var type = TypeNameEmitter.Emit(slot.Type);
            return [$"internal static {type} {name}<{Self}>({Suspended}, {parameters}, {type} ǀvalue) where {Self} : {contract} => {element} = ǀvalue;"];
        });
    }

    public static string Call(Method slot, IMistType closing, IReadOnlyList<IMistType> typeArguments, bool suspends, DiagnosticBag diagnostics)
    {
        var arguments = typeArguments.Select(TypeNameEmitter.Closed).ToList();
        var specializes = UnionSpecialization.Specializes(slot);
        var widths = MonomorphReference.MethodWidths(arguments, slot.TypeParametersList);
        var stem = specializes ? UnionSpecialization.Name(slot, arguments) : widths is null ? slot.Name : MonomorphSet.SpecializedName(slot.Name, widths);
        return Reach(slot, suspends ? $"{stem}Suspended" : stem, closing, (contract, name) =>
        {
            using var copied = specializes ? TypeEmitter.Specializing(slot, arguments)
                : widths is null ? null : Monomorph.For(slot.TypeParametersList, widths, AccessorTarget.Parameters(slot.DeclaringType!, target: null))?.Enter();
            var target = MethodEmitter.EmitSignature(slot, diagnostics, out var called);
            var signature = MethodEmitter.EmitSignature(slot, diagnostics, name,
                leadingParameter: suspends ? Suspended : $"scoped ref {Self} {Receiver}", leadingTypeParameter: Self);
            return
            [
                $"internal static {signature}",
                $"    where {Self} : {contract}, allows ref struct",
                .. MethodEmitter.ConstraintLines(slot).Select(line => $"    {line}"),
                "{",
                $"    {AbstractDispatch.Returning(target)}{(suspends ? Reached : Receiver)}.{called}({AbstractDispatch.DefaultArguments(slot)});",
                "}",
            ];
        });
    }

    public static void Emit(CSharpWriter writer)
    {
        foreach(var holder in current?.holders.Values.ToList() ?? [])
        {
            writer.WriteBlankLine();
            var parameters = holder.Parameters.Count == 0 ? "" : $"<{string.Join(", ", holder.Parameters.Select(TypeNameEmitter.Emit))}>";
            writer.WriteLine($"private static class {holder.Name}{parameters}");
            ConstraintEmitter.Emit(holder.Parameters, writer);
            using(writer.Block())
            {
                foreach(var line in holder.Lines)
                {
                    writer.WriteLine(line);
                }
            }
        }
    }

    private static (string Type, string Parameters, string Element) Element(Indexer slot, DiagnosticBag diagnostics, string receiver)
    {
        var parameters = ParameterEmitter.Emit(slot.ParametersList, diagnostics, isIndexer: true);
        var arguments = string.Join(", ", slot.ParametersList.Select(parameter => IdentifierSpelling.Of(parameter.Name)));
        if(OverloadNames.Marker(slot) is { } marker)
        {
            parameters = $"{OverloadNames.MarkerParameter(marker)}, {parameters}";
            arguments = $"{OverloadNames.MarkerArgument(marker)}, {arguments}";
        }

        return (RefKeywords.For(slot.Modifiers.IsRef, slot.Modifiers.ReturnsReadonlyRef) + TypeNameEmitter.Emit(slot.Type), parameters, $"{receiver}[{arguments}]");
    }

    private static string Reach(object slot, string stem, IMistType closing, Func<string, string, string[]> declare)
    {
        var relays = current ?? throw new InvalidOperationException("A hidden slot is reached from a body of a type being written.");
        var construction = closing as ConstructedType;
        var definition = (MemberType)(construction?.Definition ?? closing);
        var lifted = SlotLift.Lifted(definition);
        var instance = construction is not null && (lifted.Count > 0 || UnionSpecialization.NameOf(construction) is not null || Monomorph.PacksOf(definition).Count > 0) ? construction : null;
        var key = (instance ?? (IMistType)definition).FullyQualifiedName;

        if(!relays.holders.TryGetValue(key, out var holder))
        {
            holder = new Holder($"ǀHidden_{AccessorHolder.Flat(instance ?? (IMistType)definition)}",
                instance is null ? [.. AccessorTarget.Parameters(definition, target: null)] : [.. TypeParameterOccurrences.In(instance)], [], []);
            relays.holders[key] = holder;
        }

        if(!holder.Names.TryGetValue((slot, stem), out var name))
        {
            name = $"{stem}{holder.Names.Count}";
            holder.Names[(slot, stem)] = name;
            using var spelled = instance is null ? TypeNameEmitter.Unsubstituted() : TypeNameEmitter.Substituting(lifted.Count == 0 ? TypeSubstitution.ForReceiver(instance)
                : TypeSubstitution.ForParameters([.. definition.TypeParametersList, .. lifted], instance.TypeArguments));
            holder.Lines.AddRange(declare(TypeNameEmitter.Emit(instance ?? RespelledGroups.OpenOwner(definition)), name));
        }

        var arguments = holder.Parameters.Count == 0 ? "" : $"<{string.Join(", ", instance is null ? AccessorTarget.Arguments(definition, construction, target: null) : holder.Parameters.Select(TypeNameEmitter.Emit))}>";
        return $"{holder.Name}{arguments}.{name}";
    }

    private sealed record Holder(string Name, IReadOnlyList<TypeParameter> Parameters, List<string> Lines, Dictionary<(object Slot, string Stem), string> Names);

    private sealed class Scope(HiddenSlotRelays? enclosing) : IDisposable
    {
        public void Dispose()
        {
            current = enclosing;
        }
    }
}