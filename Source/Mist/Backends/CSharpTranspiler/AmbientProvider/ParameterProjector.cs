using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using ParameterModifier = Mist.ProgramModel.Model.Enums.ParameterModifier;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

internal static class ParameterProjector
{
    /// <summary>
    /// Null when any parameter cannot be projected, which skips the owning member.
    /// </summary>
    public static List<Parameter>? Project(ParameterInfo[] clrParams, Scope scope, AmbientTypeResolver resolver)
    {
        return Project(clrParams, scope, resolver, out _);
    }

    public static List<Parameter>? Project(
        ParameterInfo[] clrParams, Scope scope, AmbientTypeResolver resolver, out Type? unresolvable)
    {
        var parameters = new List<Parameter>(clrParams.Length);
        unresolvable = null;
        var trusted = clrParams is [{ Member.DeclaringType: { } declaring }, ..] ? ClrReadonlyMembers.Of(declaring) : null;

        foreach(var param in clrParams)
        {
            var clrParameterType = param.ParameterType.IsByRef
                ? param.ParameterType.GetElementType()!
                : param.ParameterType;

            if(HasPointerType(param.ParameterType))
            {
                unresolvable = clrParameterType;
                return null;
            }

            var paramType = resolver.Resolve(clrParameterType, scope, TupleElementNames.Of(param, clrParameterType));
            if(paramType is ErrorType or NotProjectedType)
            {
                unresolvable = clrParameterType;
                return null;
            }

            var modifier = BuildModifier(param);
            var projected = new Parameter(param.Name ?? "", paramType, modifier)
            {
                IsFlattened = IsParams(param) && ParamsCollection.ElementOf(paramType) is not null,
                HasNativeDefault = HasDefault(param),
                ClrDeclaresNullable = ClrNullability.ParameterIsNullable(param),
                ClrLeavesNull = modifier.Direction == ByRefDirection.Out && ClrNullability.OutMayBeNull(param),
                IsClrProjected = true,
                Reading = trusted?.ReadingOf(param) ?? ArgumentReading.Unknown,
                ClrHidesAttribute = ClrAttributes.AnyUnreadable(param.GetCustomAttributesData()),
            };
            AttributeProjector.Project(param, projected.AttributesList, scope, resolver);
            parameters.Add(projected);
        }

        return parameters;
    }

    internal static bool IsParams(ParameterInfo parameter)
    {
        const string paramArray = "System.ParamArrayAttribute";
        const string paramCollection = "System.Runtime.CompilerServices.ParamCollectionAttribute";

        return !parameter.ParameterType.IsByRef
            && ClrAttributes.Contain(parameter.GetCustomAttributesData(), paramArray, paramCollection);
    }

    /// <summary>
    /// Whether the CLR lets a call omit this parameter, the callee then supplying its default: a C#
    /// default value, or a bare <c>[Optional]</c>. A params collection is omissible too, but as an empty
    /// expanded form rather than a default.
    /// </summary>
    internal static bool HasDefault(ParameterInfo parameter)
    {
        return parameter.IsOptional && !IsParams(parameter);
    }

    /// <summary>
    /// The CLR carries no ownership tier. IsReadonly FOLLOWS THE DIRECTION rather than being decided
    /// beside it, so the two cannot disagree.
    /// </summary>
    internal static ParameterModifier BuildModifier(ParameterInfo parameter)
    {
        var isRef = parameter.ParameterType.IsByRef;
        var direction = DirectionOf(parameter, isRef);

        return new ParameterModifier(
            direction == ByRefDirection.In, isRef, OwnershipKind.Unrestricted, direction, IsScoped(parameter) || (isRef && PredatesReferringResults(parameter.Member)));
    }

    /// <summary>
    /// The calling convention a by-ref parameter demands, which the metadata flags alone do not give.
    /// <para>
    /// THE In FLAG IS NOT READONLY-NESS. <c>in</c> and <c>ref readonly</c> set it, and so do <c>[In] ref</c>
    /// and <c>[In, Out] ref</c>, which stay mutable. Only a readonly MARKER settles it: the compiler emits
    /// IsReadOnly for <c>in</c> and RequiresLocation for <c>ref readonly</c>.
    /// </para>
    /// <para>
    /// Out is tested first and excludes In, because <c>[In, Out] ref</c> sets both flags and its caller
    /// value is live, which an out parameter's is not.
    /// </para>
    /// </summary>
    private static ByRefDirection DirectionOf(ParameterInfo parameter, bool isRef)
    {
        if(!isRef)
        {
            return ByRefDirection.None;
        }

        if(parameter.IsOut && !parameter.IsIn)
        {
            return ByRefDirection.Out;
        }

        return HasReadonlyMarker(parameter) ? ByRefDirection.In : ByRefDirection.Ref;
    }

    /// <summary>
    /// Both readonly markers arrive as required custom modifiers or as attributes depending on the
    /// compiler that produced the assembly, so both surfaces are checked.
    /// </summary>
    internal static bool IsReadonlyRef(ParameterInfo? result)
    {
        return result is { ParameterType.IsByRef: true } && HasReadonlyMarker(result);
    }

    private static bool HasReadonlyMarker(ParameterInfo parameter)
    {
        const string isReadOnly = "System.Runtime.CompilerServices.IsReadOnlyAttribute";
        const string requiresLocation = "System.Runtime.CompilerServices.RequiresLocationAttribute";

        foreach(var modifier in parameter.GetRequiredCustomModifiers())
        {
            if(modifier.FullName is isReadOnly or requiresLocation)
            {
                return true;
            }
        }

        return ClrAttributes.Contain(parameter.GetCustomAttributesData(), isReadOnly, requiresLocation);
    }

    internal static bool IsScoped(ParameterInfo parameter)
    {
        return ClrAttributes.Contain(parameter.GetCustomAttributesData(), "System.Runtime.CompilerServices.ScopedRefAttribute");
    }

    /// <summary>
    /// C# reads a method by the ref-safety rules its module was compiled under. A module without the attribute predates
    /// the rule that a ref struct result may refer to what a by-ref parameter names, so that parameter counts as scoped.
    /// </summary>
    private static bool PredatesReferringResults(MemberInfo? member)
    {
        return member is ConstructorInfo or MethodInfo { ReturnType.IsByRef: false }
            && !ClrAttributes.Contain(member.Module.GetCustomAttributesData(), "System.Runtime.CompilerServices.RefSafetyRulesAttribute");
    }

    private static bool HasPointerType(Type type)
    {
        return type.IsPointer || (type.IsByRef && type.GetElementType()!.IsPointer);
    }
}