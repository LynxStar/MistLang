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
        foreach(var (type, label) in Elements(tuple, FixedPositions).TakeWhile(element => element.Type is not SpreadType))
        {
            clone.FieldsList.Add(CreateField(clone, StorageName(label, clone.FieldsList.Count), type));
        }
    }

    internal static Field? FindField(TupleNewtype clone, ConstructedType? receiver, string name)
    {
        var shape = clone.Shape!;
        var closed = shape.ElementTypes.Any(element => element is SpreadType)
            ? (ITupleType)TypeSubstitution.ForReceiver(receiver).Apply(shape, interner: null)
            : shape;
        var requested = PositionalIndex(name);
        int? index = 0;

        foreach(var (type, label) in Elements(closed, FixedPositions))
        {
            if(type is SpreadType)
            {
                index = null;
                continue;
            }

            if(requested is int position ? index == position : label == name)
            {
                return index is int existing && existing < clone.FieldsList.Count
                    ? clone.FieldsList[existing]
                    : CreateField(clone, StorageName(label, index.GetValueOrDefault()), type);
            }

            index++;
        }

        return null;
    }

    internal static IEnumerable<(IMistType Type, string? Label)> Elements(
        ITupleType shape, Func<SpreadType, IReadOnlyList<IMistType>> expand)
    {
        var names = (shape as INamedTupleType)?.ElementNames;
        for(var index = 0; index < shape.ElementTypes.Count; index++)
        {
            if(shape.ElementTypes[index] is SpreadType spread)
            {
                foreach(var element in expand(spread))
                {
                    yield return (element, null);
                }
            }
            else
            {
                yield return (shape.ElementTypes[index], names is not null && index < names.Count ? names[index] : null);
            }
        }
    }

    // The marker is outside Mist's identifier alphabet, and a named slot keeps its storage across pack widths.
    internal static string StorageName(string? label, int index)
    {
        return label is null ? $"tuple\u03bb{TupleType.PositionalName(index + 1)}" : $"tuple\u03bbNamed_{label}";
    }

    private static IReadOnlyList<IMistType> FixedPositions(SpreadType spread)
    {
        return PackTupleElements.Positions([spread])!;
    }

    private static Field CreateField(TupleNewtype clone, string name, IMistType type)
    {
        return new Field(name, type, OwnershipKind.Unrestricted,
            new MemberModifiers { Accessibility = Accessibility.Public, IsReadonly = clone.IsReadonly })
        {
            DeclaringType = clone,
        };
    }

    private static int? PositionalIndex(string name)
    {
        return name.StartsWith("Item", StringComparison.Ordinal)
            && int.TryParse(name.AsSpan(4), out var position)
            && position > 0 && name == TupleType.PositionalName(position)
                ? position - 1
                : null;
    }
}