using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Types;

internal static class TupleNewtypes
{
    public static void Bind(IEnumerable<TupleNewtype> clones, BuilderContext context)
    {
        var visited = new HashSet<TupleNewtype>();

        foreach(var clone in clones)
        {
            Bind(clone, context, visited);
        }
    }

    private static void Bind(TupleNewtype clone, BuilderContext context, HashSet<TupleNewtype> visited)
    {
        if(!visited.Add(clone))
        {
            return;
        }

        var declaration = clone.NewtypeDeclaration!;
        clone.Modifiers = ModifierBuilder.Build(declaration, context.Diagnostics, clone.DeclaringType);
        var model = context.ProgramModel;
        var source = model.ConstructorConstraintClosures.BindSubstitutionTarget(clone, clone.Scope, target: null,
            () => context.Resolver.Resolve(declaration.SourceType, clone.Scope));
        clone.CloneSourceType = source;

        var construction = source as ConstructedType;
        if((construction?.Definition ?? source) is TupleNewtype previous)
        {
            Bind(previous, context, visited);
            clone.Modifiers = clone.Modifiers with { IsReadonly = clone.IsReadonly || previous.IsReadonly };
            clone.Shape = previous.Shape is { } shape
                ? (ITupleType)TypeSubstitution.ForReceiver(construction).Apply(shape, model.TypeInterner)
                : null;
        }
        else
        {
            clone.Shape = source as ITupleType;
        }

        if(clone.Shape is not { } tuple)
        {
            return;
        }

        SynthesizeFields(clone, tuple);
        var self = clone.TypeParametersList.Count == 0
            ? (IMistType)clone
            : model.TypeInterner.GetOrCreateConstructedType(clone, clone.TypeParametersList);
        clone.CastOperatorsList.Add(NewtypeConversions.Copy(self, source, clone, isImplicit: true));
        clone.CastOperatorsList.Add(NewtypeConversions.Copy(source, self, clone, isImplicit: false));
    }

    internal static void SynthesizeFields(TupleNewtype clone, ITupleType tuple)
    {
        var types = PackTupleElements.Positions(tuple.ElementTypes)!;

        for(var index = 0; index < types.Count && types[index] is not SpreadType; index++)
        {
            clone.FieldsList.Add(CreateField(clone, index, types[index]));
        }
    }

    internal static Field CreateField(TupleNewtype clone, int index, IMistType type)
    {
        return new Field(TupleType.PositionalName(index + 1), type, OwnershipKind.Unrestricted,
            new MemberModifiers { Accessibility = Accessibility.Public, IsReadonly = clone.IsReadonly })
        {
            DeclaringType = clone,
        };
    }

    internal static int IndexOf(ITupleType shape, string name)
    {
        if(name.StartsWith("Item", StringComparison.Ordinal)
            && int.TryParse(name.AsSpan(4), out var position)
            && position > 0 && name == TupleType.PositionalName(position))
        {
            return position - 1;
        }

        if(shape is INamedTupleType named)
        {
            var positionIndex = 0;
            for(var index = 0; index < named.ElementNames.Count; index++)
            {
                if(shape.ElementTypes[index] is SpreadType spread)
                {
                    if(spread.Operand is not TypeParameter { PackLength: { } width })
                    {
                        return -1;
                    }

                    positionIndex += width;
                }
                else
                {
                    if(named.ElementNames[index] == name)
                    {
                        return positionIndex;
                    }

                    positionIndex++;
                }
            }
        }

        return -1;
    }
}