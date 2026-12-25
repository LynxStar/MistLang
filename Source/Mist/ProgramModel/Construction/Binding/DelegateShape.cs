using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// The function shape a value is called through: a structural function type's own, or the signature of
/// a CLR delegate's <c>Invoke</c>. Mist treats the two as one type, and a delegate named in source is
/// held as the projected class rather than its shape, so this is where the two spellings are made to
/// agree. A delegate is recognised by descent from <c>System.MulticastDelegate</c>, the one base every
/// CLR delegate has and nothing else does.
/// </summary>
internal static class DelegateShape
{
    private const string BaseName = "System.MulticastDelegate";

    public static IFunctionType? Of(IMistType type)
    {
        if(type is IFunctionType function)
        {
            return function;
        }

        return IsClrDelegate(type) ? InvokeShape(type) : null;
    }

    /// <summary>
    /// A CLR delegate as the ambient provider projects one a CLR signature takes: its function shape, holding
    /// the delegate it stands for. An intrinsic member is a CLR member declared in Mist, so it takes the same.
    /// </summary>
    public static IMistType Projected(IMistType type, TypeInterner interner)
    {
        return type is not IFunctionType && Of(type) is { } shape
            ? interner.GetOrCreateFunctionType(shape.ParameterTypes, shape.ReturnType, clrDelegateType: type)
            : type;
    }

    public static bool UsesReferences(IMistType type)
    {
        return InvokeOf(type) is { } method && (method.Modifiers.IsRef || method.ParametersList.Any(parameter => parameter.Modifier.IsRef));
    }

    public static bool SameShape(IFunctionType left, IFunctionType right)
    {
        if(left.ParameterTypes.Count != right.ParameterTypes.Count
            || !Same(left.ReturnType, right.ReturnType))
        {
            return false;
        }

        for(var i = 0; i < left.ParameterTypes.Count; i++)
        {
            if(!Same(left.ParameterTypes[i], right.ParameterTypes[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsClrDelegate(IMistType type)
    {
        var current = Definition(type) as ConcreteType;

        while(current is not null)
        {
            if(current.BaseType?.FullyQualifiedName == BaseName)
            {
                return true;
            }

            current = current.BaseType as ConcreteType;
        }

        return false;
    }

    private static IFunctionType? InvokeShape(IMistType type)
    {
        if(InvokeOf(type) is not { } method)
        {
            return null;
        }

        var substitution = TypeSubstitution.ForReceiver(type as ConstructedType);
        return new FunctionType(
            method.ParametersList.ConvertAll(parameter => substitution.Apply(parameter.Type, interner: null)),
            substitution.Apply(method.ReturnType, interner: null));
    }

    public static Method? InvokeOf(IMistType type)
    {
        return IsClrDelegate(type) && Definition(type) is ConcreteType definition
            ? definition.MethodsList.Find(method => method.Name == "Invoke")
            : null;
    }

    private static IMistType Definition(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    private static bool Same(IMistType left, IMistType right)
    {
        return left.FullyQualifiedName == right.FullyQualifiedName;
    }
}