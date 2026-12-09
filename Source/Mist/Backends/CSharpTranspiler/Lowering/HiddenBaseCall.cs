using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class HiddenBaseCall
{
    public static IMistType? ReceiverType(IMistType receiver, Method? selected)
    {
        var inner = AbstractDispatch.Bounds(receiver).FirstOrDefault(bound => Definition(bound) is ClassType);

        if(inner is null || selected is null || selected.Modifiers.IsIntrinsic || selected.Modifiers.IsClrProjected
            || (selected.DeclaringType as ClassType ?? AbstractDispatch.Restating(selected, inner) as ClassType) is not { } owner)
        {
            return null;
        }

        var hidden = false;
        for(var current = inner; current is not null; current = BaseOf(current))
        {
            if(ReferenceEquals(Definition(current), owner))
            {
                return hidden ? TypeNameEmitter.Closed(current) : null;
            }

            if(Definition(current) is ClassType candidate)
            {
                hidden |= candidate.MethodsList.Exists(method => method.Name == selected.Name)
                    || candidate.PropertiesList.Exists(property => property.Name == selected.Name)
                    || candidate.FieldsList.Exists(field => field.Name == selected.Name)
                    || DefaultMemberDuplication.For(candidate, candidate.MethodsList).Exists(restated =>
                        restated.Method.Name == selected.Name && AbstractDispatch.Dispatched(restated.Method));
            }
        }

        return null;
    }

    private static IMistType? BaseOf(IMistType type)
    {
        return (type, Definition(type)) switch
        {
            (ConstructedType constructed, ConcreteType { BaseType: { } baseType })
                => TypeSubstitution.ForReceiver(constructed).Apply(baseType, interner: null),
            (_, ConcreteType { BaseType: var baseType }) => baseType,
            _ => null,
        };
    }

    private static IMistType Definition(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }
}