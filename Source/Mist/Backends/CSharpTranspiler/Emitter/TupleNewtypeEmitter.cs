using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class TupleNewtypeEmitter
{
    public static void Emit(TupleNewtype clone, CSharpWriter writer)
    {
        if(clone.Shape is not { } shape
            || (Monomorph.PacksIn(clone.TypeParametersList).Count > 0
                && Monomorph.InScope()?.Owns(clone.TypeParametersList) != true))
        {
            return;
        }

        var accessibility = CarrierVisibility.Spell(clone.Modifiers.Accessibility, UnionSpecialization.GrantsAssemblyAccess(clone), clone.DeclaringType, clone);
        var readOnly = clone.IsReadonly ? "readonly " : "";
        var name = TypeEmitter.EmitTypeName(clone);
        writer.WriteLine($"{accessibility}{readOnly}struct {name}");
        ConstraintEmitter.Emit(TypeEmitter.Parameters(clone), writer);

        using(writer.Block())
        {
            var elements = TupleNewtypes.Elements(shape, spread => TypeNameEmitter.Expand([spread]))
                .Select((element, index) => (Type: TypeNameEmitter.Emit(element.Type), Name: TupleNewtypes.StorageName(element.Label, index)))
                .ToList();

            foreach(var element in elements)
            {
                writer.WriteLine($"public {readOnly}{element.Type} {element.Name};");
            }

            if(elements.Count > 0)
            {
                writer.WriteBlankLine();
                writer.WriteLine($"private {TypeEmitter.CleanName(clone)}({string.Join(", ", elements.Select(element => $"{element.Type} {element.Name}"))})");
                using(writer.Block())
                {
                    foreach(var element in elements)
                    {
                        writer.WriteLine($"this.{element.Name} = {element.Name};");
                    }
                }
            }

            if(DefaultSynthesis.IsDefaultable(clone) && !shape.ElementTypes.Any(element => element is SpreadType))
            {
                writer.WriteBlankLine();
                EmitDefault(clone, name, shape, writer);
            }

            foreach(var conversion in clone.CastOperatorsList)
            {
                writer.WriteBlankLine();
                EmitConversion(clone, name, conversion, elements.Select(element => element.Name), writer);
            }
        }
    }

    private static void EmitDefault(TupleNewtype clone, string selfName, ITupleType shape, CSharpWriter writer)
    {
        using var witnessing = DefaultWitnesses.Witnessing(clone);
        var parameters = SlotRoutes.HiddenParameters(SlotRoutes.Carried(clone)).Concat(DefaultWitnesses.FactoryParameters(clone));
        var values = TypeNameEmitter.Expand(shape.ElementTypes).Select(DefaultSynthesis.StorageZero);
        writer.WriteLine($"public static {selfName} {DefaultSynthesis.FactoryName}({string.Join(", ", parameters)}) => new {selfName}({string.Join(", ", values)});");
    }

    private static void EmitConversion(
        TupleNewtype clone, string selfName, CastOperator conversion, IEnumerable<string> fields, CSharpWriter writer)
    {
        var source = clone.CloneSourceType!;
        var sourceName = TypeNameEmitter.Emit(source);
        var slots = fields.ToList();
        var values = slots.Select((field, index) =>
            $"value.{(!conversion.IsImplicit && source is ITupleType ? TupleType.PositionalName(index + 1) : field)}");
        var args = string.Join(", ", values);

        if(!conversion.IsImplicit)
        {
            writer.WriteLine($"public static explicit operator {selfName}({sourceName} value) => new {selfName}({args});");
            return;
        }

        var tuple = slots.Count > 1 ? $"({args})" : $"new {TypeNameEmitter.Emit(clone.Shape!)}({args})";
        var result = source is ITupleType ? tuple : $"({sourceName})({tuple})";
        writer.WriteLine($"public static implicit operator {sourceName}({selfName} value) => {result};");
    }
}