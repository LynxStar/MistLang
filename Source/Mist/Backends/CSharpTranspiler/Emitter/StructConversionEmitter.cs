using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// Flattening leaves the derived struct with no type relationship to what it absorbed, so the
/// assignability Mist's inheritance implies has to be supplied explicitly. It is a copy because a
/// conversion's value is independent of its source, and because <see cref="FlattenedStruct.Fields"/>
/// rules out reinterpreting one.
/// </summary>
internal static class StructConversionEmitter
{
    public static void Emit(
        StructType derived,
        AbsorbedAncestor ancestor,
        CSharpWriter writer,
        DiagnosticBag diagnostics)
    {
        using var inherited = TypeEmitter.Substituting(ancestor.Path);
        var ancestorFlattened = new StructFlattener(diagnostics).Flatten(ancestor.Definition);
        var members = StructAncestorFactory.Members(ancestorFlattened, derived);
        var factory = StructAncestorFactory.Name(ancestorFlattened);

        // A conversion operator has to name its enclosing type exactly, so both sides carry their
        // type parameters. The ancestor is named as it was inherited rather than by its definition,
        // which is the difference between `Container<T>` and a bare `Container`.
        var derivedName = TypeEmitter.EmitTypeName(derived);

        var named = TypeNameEmitter.EmitNamed(ancestor.Reference);
        var carried = members.Zip(StructAncestorFactory.MemberTypes(ancestorFlattened)).ToList();

        foreach(var ancestorName in new[] { named, TypeNameEmitter.EmitNominal(ancestor.Reference) }.Distinct(StringComparer.Ordinal))
        {
            writer.WriteLine($"public static implicit operator {ancestorName}({derivedName} value)");
            using(writer.Block())
            {
                using var operand = SlotReach.OfConverted(derived, "value");
                var arguments = BodyEmitter.SlotValues(ancestor.Reference, diagnostics, "value");
                arguments.AddRange(DefaultWitnesses.Arguments(DefaultWitnesses.Stored(ancestor.Definition), ancestor.Reference, "value") ?? []);
                arguments.AddRange(ConstructorWitnesses.Arguments(ConstructorWitnesses.Stored(ancestor.Definition), ancestor.Reference, "value"));
                arguments.AddRange(carried.Select(member => (Value: $"value.{IdentifierSpelling.Of(member.First.Carried)}", Type: member.Second))
                    .Select(member => ancestorName == named ? member.Value : Nominal(member.Type, member.Value)));
                arguments.Add(members.Any(member => member.TypeName.TrimEnd('?') == TypeNameEmitter.Dynamic) ? $"default({StructAncestorFactory.MarkerType})" : "default");

                writer.WriteLine($"return {ancestorName}.{factory}({string.Join(", ", arguments)});");
            }
        }
    }

    // C# converts neither an array nor a tuple of `dynamic` to one of the nominal closing, though each element converts.
    private static string Nominal(IMistType type, string value)
    {
        var closed = BodyEmitter.Unaliased(TypeNameEmitter.Closed(type));
        return !DynamicOperands.Respells(closed) || DynamicOperands.Spells(closed) ? value
            : closed is ITupleType tuple ? $"({string.Join(", ", tuple.ElementTypes.Select((element, i) => Nominal(element, $"{value}.Item{i + 1}")))})"
            : $"({TypeNameEmitter.EmitNominal(closed)})(object){value}!";
    }
}