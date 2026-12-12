using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Which <c>Clone()</c> calls give a value nothing else holds (ownership-v3 Requirements 6.3 and 6.4). The
/// <c>IClonable</c> slot is trusted because every filler is verified: an ordinary one by the freshness rule of
/// Requirement 6.2, an owned one by its owned return and the conformance rule that demands it.
/// </summary>
internal static class CloneCalls
{
    public static bool IsSlot(Method method)
    {
        var declared = method.SourceDeclaration ?? method;

        return IsClone(declared) && declared.DeclaringType is AbstractType declaring
            && string.Equals(declaring.FullyQualifiedName, WellKnownTypes.IClonable.FullyQualifiedName, StringComparison.Ordinal);
    }

    public static bool IsTrusted(Method method)
    {
        var declared = method.SourceDeclaration ?? method;

        if(!IsClone(declared) || declared.Modifiers.IsClrProjected || declared.Modifiers.IsAsync)
        {
            return false;
        }

        return declared.IsDerivedClone || IsSlot(declared)
            || (declared is { Body: not null } && (declared.DeclaringType ?? declared.DeclaringBlock?.ResolvedReceiverType) is { } declaring
                && declaring is ConcreteType or ConstructedType { Definition: ConcreteType } && !OwnedDeclarations.IsOwned(declaring));
    }

    public static bool IsVerified(Method method, Signatures? published)
    {
        var declared = method.SourceDeclaration ?? method;

        return IsTrusted(declared) && (declared.IsDerivedClone || (!IsSlot(declared) && published?.Of(declared).ReturnsFresh == true));
    }

    public static bool YieldsOwned(InvocationExpression call)
    {
        return call.Method is { } method && IsSlot(method)
            && Operands.ReceiverOf(call)?.Type is TypeParameter parameter && OwnedTypes.ConstrainedOwned(parameter);
    }

    public static bool IsClone(Method method)
    {
        return method is { Name: "Clone", ParametersList.Count: 0, Modifiers.IsStatic: false };
    }
}