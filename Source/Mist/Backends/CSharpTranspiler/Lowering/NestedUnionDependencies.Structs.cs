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
        foreach(var type in SourceTypes.Of(model).OfType<StructType>())
        {
            foreach(var named in Receivers(type).SelectMany(receiver => Respelled(type, receiver)).SelectMany(Named))
            {
                if(Definition(named) is DeclaredType { DeclaringType: not StructType } && !IsWithin(named, type) && !CopyVisibility.Exposes(type, named))
                {
                    yield return named;
                }
            }
        }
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
        var methods = type.EnumerateDelegates().Where(method => IsRespelled(method.Modifiers)).SelectMany(method => Closed(
            [.. method is Constructor ? method.ParametersList.Select(parameter => parameter.Type) : MethodEmitter.SignatureTypes(method)], method, receiver));
        var storage = type.FieldsList.Where(field => IsRespelled(field.Modifiers)).Select(field => field.Type)
            .Concat(type.PropertiesList.Where(property => IsRespelled(property.Modifiers)).Select(property => property.Type));
        var indexers = type.IndexersList.Where(indexer => IsRespelled(indexer.Modifiers))
            .SelectMany(indexer => indexer.ParametersList.Select(parameter => parameter.Type).Append(indexer.Type));
        var nested = type.NestedTypes.Where(nested => IsRespelled(Declarations.ModifiersOf(nested))).SelectMany(Exposed);
        return methods.Concat(storage.Concat(indexers).Concat(nested).Select(named => receiver.Apply(named, interner: null)));
    }

    private static bool IsRespelled(MemberModifiers? modifiers)
    {
        return modifiers?.Accessibility == Accessibility.Protected;
    }
}