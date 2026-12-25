using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction;

internal static class ValueStorage
{
    public static StorageLayout Describe(IMistType type)
    {
        if(type is NamedTupleType named)
        {
            type = named.Underlying;
        }

        if(type is TupleType tuple)
        {
            return TupleLayout(tuple);
        }

        if(Defaultability.SpreadShape(type) is { } spread)
        {
            return new StorageLayout(true, spread.ElementTypes.Select((element, index) =>
                new StorageField(TupleType.PositionalName(index + 1), element is SpreadType { Operand: TypeParameter pack } ? pack.ElementAt(0) : element)).ToArray());
        }

        var receiver = type as ConstructedType;
        if((receiver?.Definition ?? type) is not StructType definition)
        {
            return new StorageLayout(false, []);
        }

        var substitution = TypeSubstitution.ForReceiver(receiver);
        if(definition.ImportedStorage is { } imported)
        {
            var storage = imported.Fields.AsEnumerable();
            if(!imported.IsComplete)
            {
                storage = storage.Concat(definition.FieldsList
                    .Where(field => !field.Modifiers.IsStatic && !imported.Fields.Any(known => ReferenceEquals(known.Field, field)))
                    .Select(field => new StorageField(field.Name, field.Type, field)));
            }

            return new StorageLayout(imported.IsComplete,
                storage.Select(field => field with { Type = substitution.Apply(field.Type, interner: null) }).ToArray(),
                imported.BaseType is { } inherited ? substitution.Apply(inherited, interner: null) : null);
        }

        var fields = definition.FieldsList.Where(field => !field.Modifiers.IsStatic)
            .Select(field => new StorageField(field.Name, substitution.Apply(field.Type, interner: null), field))
            .Concat(definition.PropertiesList.Where(property => !property.Modifiers.IsStatic && property.HasBackingStorage)
                .Select(property => new StorageField(property.Name, substitution.Apply(property.Type, interner: null))))
            .ToArray();
        var complete = !definition.IsIntrinsic && definition.ClrMetadataName is null && !definition.BaseUnresolved;
        return new StorageLayout(complete, fields,
            definition.BaseType is { } baseType ? substitution.Apply(baseType, interner: null) : null);
    }

    private static StorageLayout TupleLayout(TupleType tuple)
    {
        var fields = new List<StorageField>();
        int? index = 0;
        foreach(var field in tuple.PositionalFields)
        {
            if(field.Type is SpreadType { Operand: TypeParameter { PackLength: { } length } parameter })
            {
                for(var i = 0; i < length; i++)
                {
                    fields.Add(TupleField(field.Name, parameter.ElementAt(i), index));
                    index++;
                }
            }
            else if(field.Type is SpreadType)
            {
                index = null;
            }
            else
            {
                fields.Add(TupleField(field.Name, field.Type, index, field));
                index++;
            }
        }

        return new StorageLayout(index.HasValue, fields);
    }

    private static StorageField TupleField(string declaredName, IMistType type, int? index, IField? field = null)
    {
        var name = index is { } position ? TupleType.PositionalName(position + 1) : declaredName;
        return new StorageField(name, type, field) { TupleElementIndex = index };
    }
}