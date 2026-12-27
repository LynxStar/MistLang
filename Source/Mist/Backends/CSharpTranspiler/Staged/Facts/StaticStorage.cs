using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal static class StaticStorage
{
    public static bool NeedsDefault(IMistType type)
    {
        if(type is ConstructedType { Definition: StructType structure } && structure.TypeParametersList.Any(slot => slot.IsDependent))
        {
            return true;
        }

        return Defaultability.HasDefault(type) && DefaultValues.Of(type).Kind is DefaultKind.Instance or DefaultKind.Text or DefaultKind.Tuple;
    }

    public static IEnumerable<ClosedField> Order(IEnumerable<ClosedField> fields)
    {
        var all = fields.ToArray();
        var statics = all.Where(field => field.Declaration.Modifiers.IsStatic).ToArray();
        var pending = statics.Where(field => field is { Declaration.Initializer: null, Initializer: not null }).ToList();
        if(pending.Count == 0)
        {
            return all;
        }

        var dependencies = pending.ToDictionary(field => field.Declaration, Dependencies);
        var written = new Queue<ClosedField>(statics.Where(field => !dependencies.ContainsKey(field.Declaration)));
        var remaining = statics.Select(field => field.Declaration.Name).ToHashSet();
        for(var index = 0; index < all.Length; index++)
        {
            if(!all[index].Declaration.Modifiers.IsStatic)
            {
                continue;
            }

            var ready = pending.FindIndex(field => !dependencies[field.Declaration].Overlaps(remaining));
            if(ready < 0 && written.TryDequeue(out var next))
            {
                all[index] = next;
            }
            else
            {
                var position = Math.Max(ready, 0);
                all[index] = pending[position];
                pending.RemoveAt(position);
            }

            remaining.Remove(all[index].Declaration.Name);
        }

        return all;
    }

    private static HashSet<string> Dependencies(ClosedField field)
    {
        var owner = field.Declaration.DeclaringType;
        var names = new HashSet<string>();
        foreach(var node in Inputs(DefaultValues.Of(field.Type)).SelectMany(BodyWalker.DescendantsAndSelf))
        {
            var name = node switch
            {
                FieldReferenceExpression read when read.Field.DeclaringType == owner => read.Field.Name,
                MemberAccessExpression { Member: FieldResult read } when read.Field.DeclaringType == owner => read.Field.Name,
                PropertyReferenceExpression read when read.Property.DeclaringType == owner => read.Property.Name,
                MemberAccessExpression { Member: PropertyResult read } when read.Property.DeclaringType == owner => read.Property.Name,
                _ => null,
            };
            if(name is not null)
            {
                names.Add(name);
            }
        }

        return names;
    }

    private static IEnumerable<Expression> Inputs(DefaultValue plan)
    {
        if(plan.Kind is not (DefaultKind.Instance or DefaultKind.Tuple))
        {
            yield break;
        }

        if(!plan.BypassConstructor && Defaultability.DeclarationOf(plan.Type) is { } owner)
        {
            foreach(var slot in InstanceStorage.Of(owner))
            {
                if(slot.Initializer is { } initial)
                {
                    yield return initial;
                }
            }
        }

        foreach(var fill in plan.Fills)
        {
            if(fill.Entry is { } entry)
            {
                yield return entry.Value;
            }
            else if(fill.Value is { } child)
            {
                foreach(var input in Inputs(child))
                {
                    yield return input;
                }
            }
        }
    }
}