using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal interface IDelegateFacts
{
    IConstructedType? Construction(IMistType subject);
    IConcreteType? Concrete(IMistType subject);
    IClosingSubstitution ForReceiver(IMistType subject);
    IMistType Apply(IClosingSubstitution closing, IMistType subject);
    IFunctionType Function(IReadOnlyList<IMistType> inputs, IMistType result);
    IFunctionType Intern(object interner, IFunctionType shape, IMistType original);
}

internal static class DelegateProjection
{
    public static IFunctionType? Of(IMistType subject, IDelegateFacts facts)
    {
        if(subject is IFunctionType function)
        {
            return function;
        }

        if(InvokeOf(subject, facts) is IMethod method)
        {
            var closing = facts.ForReceiver(subject);
            var parameters = method.Parameters;
            var inputs = new List<IMistType>(parameters.Count);
            for(var i = 0; i < parameters.Count; i++)
            {
                inputs.Add(facts.Apply(closing, parameters[i].Type));
            }

            return facts.Function(inputs, facts.Apply(closing, method.ReturnType));
        }

        return null;
    }

    public static IMistType Projected(IMistType subject, object interner, IDelegateFacts facts)
    {
        if(subject is IFunctionType)
        {
            return subject;
        }

        if(Of(subject, facts) is IFunctionType shape)
        {
            return facts.Intern(interner, shape, subject);
        }

        return subject;
    }

    public static IMethod? InvokeOf(IMistType subject, IDelegateFacts facts)
    {
        var definition = subject;
        if(facts.Construction(subject) is IConstructedType constructed)
        {
            definition = constructed.Definition;
        }

        if(facts.Concrete(definition) is IConcreteType owner && IsDelegate(owner, facts))
        {
            var methods = owner.Methods;
            for(var i = 0; i < methods.Count; i++)
            {
                if(methods[i].Name == "Invoke")
                {
                    return methods[i];
                }
            }
        }

        return null;
    }

    private static bool IsDelegate(IConcreteType owner, IDelegateFacts facts)
    {
        var current = owner;
        while(current.BaseType is IMistType parent)
        {
            if(parent.FullyQualifiedName == "System.MulticastDelegate")
            {
                return true;
            }

            if(facts.Concrete(parent) is IConcreteType next)
            {
                current = next;
            }
            else
            {
                return false;
            }
        }

        return false;
    }

    public static bool UsesReferences(IMistType subject, IDelegateFacts facts)
    {
        if(InvokeOf(subject, facts) is IMethod method)
        {
            if(method.Modifiers.IsRef)
            {
                return true;
            }

            var parameters = method.Parameters;
            for(var i = 0; i < parameters.Count; i++)
            {
                if(parameters[i].Modifier.IsRef)
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static bool SameShape(IFunctionType left, IFunctionType right)
    {
        if(left.ParameterTypes.Count != right.ParameterTypes.Count
            || left.ReturnType.FullyQualifiedName != right.ReturnType.FullyQualifiedName)
        {
            return false;
        }

        for(var i = 0; i < left.ParameterTypes.Count; i++)
        {
            if(left.ParameterTypes[i].FullyQualifiedName != right.ParameterTypes[i].FullyQualifiedName)
            {
                return false;
            }
        }

        return true;
    }
}