using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Lowering;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.LoweredBodies;

/// <summary>
/// How C# holds an optional and a union, for the steps that make, ask and open one. An optional is the payload's
/// nullable form, of either kind, so every spelling here is one C# accepts for a nullable struct and for a nullable
/// reference alike and none asks which it is. A union is the carrier the existing backend declares, reached through
/// the names and predicates that backend already has.
/// </summary>
internal sealed partial class LoweredBodyPrinter
{
    private static string Absent(Constant constant)
    {
        return $"default({TypeNameEmitter.Emit(constant.Type)})";
    }

    private string? Lifting(Mist.Lowering.Convert convert, string value)
    {
        return convert.Kind switch
        {
            ConvertKind.Present => value,
            ConvertKind.Unwrap => $"(({TypeNameEmitter.Emit(convert.Type)})({value}!))",
            ConvertKind.Enter when Carrier(convert.Type) is { } union => UnionEntry.NeedsFactory(union, convert.Value.Type)
                ? $"{TypeNameEmitter.Emit(convert.Type)}.{UnionCarrierNames.EntryFactory(convert.Value.Type, union)}({value})"
                : $"(({TypeNameEmitter.Emit(convert.Type)})({value}))",
            ConvertKind.Take when Carrier(convert.Value.Type) is { } union
                => $"(({TypeNameEmitter.Emit(convert.Type)})({Atom(convert.Value)}.{BodyEmitter.TestedEntry(convert.Type, union)}!))",
            ConvertKind.Spread when Carrier(convert.Type) is not null && Carrier(convert.Value.Type) is not null
                => UnionCarriers.Entering(convert.Value.Type, convert.Type) is var (opening, closing)
                    ? $"{opening}{value}{closing}"
                    : $"(({TypeNameEmitter.Emit(convert.Type)})({value}))",
            _ => null,
        };
    }

    private string? Asking(Test test)
    {
        return test switch
        {
            { Kind: TestKind.IsPresent } => $"({Atom(test.Value)} is not null)",
            { Kind: TestKind.IsAbsent } => $"({Atom(test.Value)} is null)",
            { Kind: TestKind.Holds, Tested: { } tested } when Carrier(test.Value.Type) is { } union => OptionalUnion.IsVoid(tested)
                ? $"{Atom(test.Value)}.{UnionCarrierNames.TagTest(tested, union)}"
                : $"({Atom(test.Value)}.{BodyEmitter.TestedEntry(tested, union)} is {TypeNameEmitter.EmitUnannotated(tested)})",
            _ => null,
        };
    }

    private string Payload(PayloadPlace payload, bool writes)
    {
        if(payload.Optional is MemberPlace { Property: not null } or StaticPlace { Property: not null })
        {
            Refuse("printer: payload reached in place inside an optional property");
        }

        var optional = Place(payload.Optional, writes);
        return TypeNameEmitter.IsValueKind(payload.Type) ? NullableLocations.Value(optional) : writes ? optional : $"{optional}!";
    }

    private UnionType? Carrier(IMistType type)
    {
        if(UnknownUnions.Carrier(type) is not { } union)
        {
            return null;
        }

        if(UnionStorage.Members(union).Count != union.Constituents.Count || UnionStorage.HasSiblingClosings(union)
            || union.Constituents.Any(StoredLocations.InCarrier) || !UnionCarrierEmitter.IsDeclarable(union))
        {
            Refuse("printer: union whose carrier shares an entry, stores a constituent in place or asks the object it holds");
        }

        return union;
    }
}