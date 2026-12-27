using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Storage;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Conversion = Mist.Backends.CSharpTranspiler.Staged.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Staged.Tree;

internal sealed partial class TreeBuilder
{
    private static CsFile CarrierFile(CarrierLayout layout)
    {
        var fields = new List<CsField>();
        if(layout.Result)
        {
            fields.Add(new CsField(Accessibility.Public, false, true, BooleanType, "Success", null));
        }

        fields.Add(new CsField(Accessibility.Public, false, true, TextType, "Tag", null));
        fields.Add(new CsField(Accessibility.Public, false, true, ObjectType, "Payload", null));
        var signature = new CsSignature(layout.Type, layout.Type.Name, null, false, [.. fields.Select(field => field.Type)]);
        var parameters = Parameters(signature);
        var body = new CsBlock([.. fields.Select((field, index) =>
            new CsAssign(new CsMember(new CsThis(), field.Name), new CsVariable(parameters[index])))]);
        var constructor = new CsMethod(Accessibility.Public, signature, parameters, null, body);
        var declaration = new CsDeclaration(layout.Type, Accessibility.Public, layout.Result ? CsKind.Class : CsKind.Struct,
            false, layout.Result, [], [.. fields], [constructor]);
        return new CsFile(DeclarationOrigin.SupportFile, declaration);
    }

    private bool Union(IMistType type)
    {
        return representation.Carriers.TryGetValue(TypeClasses.Unaliased(type), out var layout) && !layout.Result;
    }

    private CsExpression Presence(Operand subject)
    {
        return Union(subject.Type) ? new CsNotNull(Boxed(subject)) : Optional(subject).HasValue(Value(subject));
    }

    private CsExpression Boxed(Operand input)
    {
        if(Representation.Holds(input.Type) == Held.OnStackOnly)
        {
            throw new UnsupportedConstructException($"boxing stack-only {input.Type.Name}");
        }

        if(representation.Optionals.GetValueOrDefault(TypeClasses.Unaliased(input.Type)) is OptionalStorage.Slot slot)
        {
            var value = Value(input);
            return new CsConditional(slot.HasValue(value), new CsCast(ObjectType, slot.Unwrap(value)), new CsDefault(ObjectType));
        }

        return Union(input.Type) ? new CsMember(Value(input), "Payload") : new CsCast(ObjectType, Value(input));
    }

    private static CsLiteral TagOf(IMistType type)
    {
        return new CsLiteral(TypeClasses.Unaliased(type).FullyQualifiedName, TextType);
    }

    private CsExpression Tag(Operand input)
    {
        return Union(input.Type) ? new CsMember(Value(input), "Tag") : TagOf(TypeClasses.Payload(input.Type) ?? input.Type);
    }

    private CsNew Wrap(Conversion wrap)
    {
        var storage = representation.Types[wrap.Type];
        var tag = Tag(wrap.Value);
        var value = representation.Types[wrap.Value.Type] is CsVoid ? new CsDefault(ObjectType) : Boxed(wrap.Value);
        return wrap.Kind is ConvertKind.Success or ConvertKind.Failure
            ? new CsNew(storage, [new CsLiteral(wrap.Kind == ConvertKind.Success, BooleanType), tag, value])
            : new CsNew(storage, [tag, value]);
    }

    private CsExpression Extract(Conversion take)
    {
        var result = take.Kind == ConvertKind.ResultValue;
        var source = take.Value;
        var storage = Representation.Stored(representation.Types[take.Type]);
        if(representation.Types[take.Type] is CsVoid)
        {
            return new CsDefault(storage);
        }

        var value = result ? new CsMember(Value(source), "Payload") : Boxed(source);
        if(Union(take.Type))
        {
            var tag = result ? new CsMember(Value(source), "Tag") : Tag(source);
            return new CsNew(storage, [tag, value]);
        }

        if(representation.Optionals.GetValueOrDefault(TypeClasses.Unaliased(take.Type)) is OptionalStorage.Slot slot)
        {
            return new CsConditional(new CsNotNull(value), slot.Present(new CsCast(slot.Payload, value)), slot.Absent);
        }

        return new CsCast(storage, value);
    }
}