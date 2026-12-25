using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class NestedUnionDependencies
{
    /// <summary>
    /// The types a struct's protected members name that do not reach as far as <see cref="StructAccessibility"/> spells
    /// those members. The type is widened rather than the member narrowed, because a derived struct still has to reach
    /// the member.
    /// </summary>
    private static IEnumerable<IMistType> RespelledExposures(ProgramModelClass model)
    {
        foreach(var type in EmittedSources.Types(model).OfType<StructType>())
        {
            foreach(var named in Receivers(type).SelectMany(receiver => Respelled(type, receiver)).SelectMany(Named))
            {
                if(IsRestricted(named) && !IsRespelled(named) && !CopyVisibility.Exposes(type, named) && !IsConfined(named, type))
                {
                    yield return named;
                }
            }
        }
    }

    internal static bool IsConfined(IMistType type, StructType holder)
    {
        var pending = new Queue<IMistType>(Named(type).Where(named => !CopyVisibility.Exposes(holder, named)));
        var seen = new HashSet<(IMistType Definition, string Name)>();
        while(pending.TryDequeue(out var named))
        {
            if(!IsRestricted(named) || !seen.Add(Key(named)))
            {
                continue;
            }

            var definition = (DeclaredType)Definition(named);
            if(definition.Assembly.Kind == MistAssemblyKind.Ambient)
            {
                return true;
            }

            var reach = IsRespelled(named) ? (StructType)definition.DeclaringType! : null;
            foreach(var exposed in Exposed(named).SelectMany(Named).Where(exposed => !IsWithin(exposed, definition)))
            {
                if(reach is null || !CopyVisibility.Exposes(reach, exposed))
                {
                    pending.Enqueue(exposed);
                }
            }
        }

        return false;
    }

    internal static IEnumerable<IMistType> Written(object member)
    {
        return member switch
        {
            Constructor constructor => constructor.ParametersList.Select(parameter => parameter.Type),
            Method method => MethodEmitter.SignatureTypes(method),
            Indexer indexer => indexer.ParametersList.Select(parameter => parameter.Type).Append(indexer.Type),
            Property property => [property.Type],
            Field field => [field.Type],
            IMistType type => [type],
            _ => throw new InvalidOperationException($"ICE: '{member.GetType().Name}' is not a member a struct declares"),
        };
    }

    private static bool IsRestricted(IMistType type)
    {
        return Definition(type) is DeclaredType { DeclaringType: not null } definition
            && Declarations.ModifiersOf(definition)?.Accessibility is Accessibility.Private or Accessibility.Protected;
    }

    private static bool IsRespelled(IMistType type)
    {
        return Definition(type) is DeclaredType { DeclaringType: StructType } definition && IsRespelled(Declarations.ModifiersOf(definition));
    }

    private static IEnumerable<TypeSubstitution> Receivers(StructType type)
    {
        for(MistType? current = type; current is not null; current = current.DeclaringType)
        {
            if(current is MemberType member && UnionSpecialization.Specializes(member))
            {
                return UnionSpecialization.InstancesOf(member).Select(TypeSubstitution.ForReceiver);
            }
        }

        return [TypeSubstitution.ForReceiver(null)];
    }

    private static IEnumerable<IMistType> Respelled(StructType type, TypeSubstitution receiver)
    {
        var methods = type.EnumerateDelegates().Where(method => IsRespelled(method.Modifiers)).SelectMany(method => Closed([.. Written(method)], method, receiver));
        var storage = type.FieldsList.Where(field => IsRespelled(field.Modifiers)).SelectMany(Written)
            .Concat(type.PropertiesList.Where(property => IsRespelled(property.Modifiers)).SelectMany(Written));
        var indexers = type.IndexersList.Where(indexer => IsRespelled(indexer.Modifiers)).SelectMany(Written);
        var nested = type.NestedTypes.Where(nested => IsRespelled(Declarations.ModifiersOf(nested))).SelectMany(Exposed);
        return methods.Concat(storage.Concat(indexers).Concat(nested).Select(named => receiver.Apply(named, interner: null)));
    }

    private static bool IsRespelled(MemberModifiers? modifiers)
    {
        return modifiers?.Accessibility == Accessibility.Protected;
    }
}