using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The per-element members a spread declaration stands for: <c>public TArgs... Item;</c> exposes
/// the aggregate <c>Item</c> and one projection <c>Item1</c> .. <c>ItemN</c>.
/// <para>
/// PROJECTED RATHER THAN STORED, whichever kind the declaration used. The aggregate holds the
/// values and each element reads through it, so writing one is writing the other -- which is what
/// the declaration means and what independent backing fields would quietly break, since the
/// constructor fills only the aggregate. C# names a tuple's elements Item1..ItemN whatever the
/// aggregate is called, and does so at every width: the zero and one cases emit as ValueTuple
/// rather than as tuple syntax, which has those members too.
/// </para>
/// </summary>
internal static class SpreadProjectionEmitter
{
    public static void Emit(MemberType type, FlattenedStruct? flattened, CSharpWriter writer, ref bool anyEmitted, bool inHolder = false)
    {
        var fields = flattened is not null
            ? flattened.Fields.Select(field => (field.Field, field.Type, field.Field.Modifiers with { Accessibility = field.Accessibility }))
            : ((type as ConcreteType)?.FieldsList ?? []).Select(field => (field, field.Type, field.Modifiers));

        foreach(var (field, held, modifiers) in fields.Where(field => StaticHolders.IsHeld(field.Item1, type) == inHolder))
        {
            var target = SetterTarget(field.Name, type, modifiers.IsStatic && !inHolder);
            Func<string, string>? write = FieldEmitter.IsReadonly(field, type.IsReadonly)
                ? null
                : PackedEmitter.Stores(field) ? item => WriteBack(target, "set", item)
                : item => $"set => {target}.{item} = value;";
            EmitFamily(field.Name, field.Type, held, Placed(modifiers, inHolder), write, writer, ref anyEmitted);
        }

        foreach(var property in (flattened?.Properties ?? (IReadOnlyList<Property>)type.PropertiesList).Where(property => StaticHolders.IsHeld(property, type) == inHolder))
        {
            using var inherited = TypeEmitter.Substituting(flattened?.PropertyPaths.GetValueOrDefault(property));
            var access = AccessorAccess.Of(property, inHolder, type as StructType);
            EmitFamily(
                property.Name, property.Type, property.Type, Placed(property.Modifiers, inHolder), WriteBack(property, type, access.Setter, inHolder), writer, ref anyEmitted, access);
        }
    }

    private static MemberModifiers Placed(MemberModifiers modifiers, bool inHolder)
    {
        return inHolder ? new MemberModifiers { Accessibility = StaticHolders.Reach(modifiers.Accessibility) } : modifiers;
    }

    /// <summary>
    /// A property hands back a COPY of the tuple, so an element cannot be assigned through it the way a
    /// field's can: the setter reads the aggregate, changes the one element and stores it back, at the
    /// setter's own accessibility -- private for the setter a flattened struct gives an inherited
    /// get-only property.
    /// </summary>
    private static Func<string, string>? WriteBack(Property property, MemberType type, string access, bool inHolder)
    {
        if(property.Setter is null)
        {
            return null;
        }

        var keyword = ReadonlySetters.EmitsInit(property, type) ? "init" : "set";
        var target = SetterTarget(property.Name, type, property.Modifiers.IsStatic && !inHolder);
        return item => WriteBack(target, $"{access}{keyword}", item);
    }

    private static string SetterTarget(string name, MemberType owner, bool isStatic)
    {
        if(name != "value")
        {
            return IdentifierSpelling.Of(name);
        }

        return isStatic ? $"{TypeEmitter.EmitTypeName(owner)}.value" : "this.value";
    }

    private static string WriteBack(string aggregate, string accessor, string item)
    {
        var copy = IdentifierSpelling.Generated("aggregate", "");
        return $"{accessor} {{ var {copy} = {aggregate}; {copy}.{item} = value; {aggregate} = {copy}; }}";
    }

    private static void EmitFamily(
        string stem,
        IMistType declaredType,
        IMistType held,
        MemberModifiers modifiers,
        Func<string, string>? write,
        CSharpWriter writer,
        ref bool anyEmitted,
        AccessorAccess? access = null)
    {
        if(!SpreadMember.IsSpread(declaredType) || Elements(held) is not { } expansion)
        {
            return;
        }

        var emitted = MemberModifierEmitter.Emit(modifiers, emitReadonly: false, access: access?.Member);

        for(var i = 0; i < expansion.Count; i++)
        {
            var element = TypeNameEmitter.Emit(expansion[i]);
            var item = $"Item{i + 1}";
            var read = $"{access?.Getter}get => {IdentifierSpelling.Of(stem)}.{item};";
            var accessors = write is null ? read : $"{read} {write(item)}";

            TypeEmitter.SeparateMember(writer, ref anyEmitted);
            writer.WriteLine($"{emitted}{element} {stem}{i + 1} {{ {accessors} }}");
        }
    }

    internal static List<IMistType>? Elements(IMistType held)
    {
        if(TypeNameEmitter.Closed(held) is not TupleType tuple)
        {
            return null;
        }

        var elements = new List<IMistType>();

        foreach(var element in tuple.ElementTypes)
        {
            if(element is not SpreadType spread)
            {
                elements.Add(element);
                continue;
            }

            if(MonomorphReference.Elements(TypeNameEmitter.Closed(spread.Operand)) is not { } spliced)
            {
                return null;
            }

            elements.AddRange(spliced);
        }

        return elements;
    }
}