using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// What a release does with the value its <c>Drop</c> hands back. The type declaring such a Drop carries a step of its own
/// (<see cref="ReturnStep"/>) that calls the Drop and ends what it returned, so a release writes out its own Drop, and at most
/// the step of the type that came back. The steps call each other at run time, which is what lets a chain of any length, or
/// one that reaches its own type again, end without the compiler unrolling it. A CLR type has no step to call and its value owes
/// nothing, so only there does a repeated type stop the release.
/// </summary>
internal static partial class DropInsertion
{
    public const string ReturnStep = "ǀdropReturned";

    [ThreadStatic]
    private static HashSet<IMistType>? unrolled;

    public static bool HasReturnStep(IMistType type)
    {
        return DeclaredReturn(type) is { Drop.Modifiers.IsClrProjected: false } declared
            && (TypeParameterOccurrences.In(declared.Drop.ReturnType).Count > 0 || Owes(CompletedReturn(declared.Drop.ReturnType)))
            && !(StructDrop(type) is { } drop && AsyncStructReceiver.NeedsCell(drop));
    }

    public static bool EmitsReturnStep(MemberType type)
    {
        return HasReturnStep(type) && (type is StructType || ReferenceEquals(DeclaredReturn(type)?.Owner, type));
    }

    public static bool AwaitsReturnStep(IMistType type)
    {
        return !RefStructs.Is(type) && TaskOfDrop(type) is { } task && Optional(task) is null;
    }

    private static bool Owes(IMistType type)
    {
        return ExitAction(type) is not null || IsDroppableParameter(type) || IsOwnedParameter(type);
    }

    private static IMistType CompletedReturn(IMistType returned)
    {
        while(TaskResult.Of(Optional(returned) ?? returned) is { } result)
        {
            returned = result;
        }

        return returned;
    }

    private static bool EndsThroughStep(IMistType type)
    {
        return unrolled is not null && HasReturnStep(type) && !ReturnsOwnArgument(type);
    }

    private static bool ReturnsOwnArgument(IMistType type)
    {
        return DeclaredReturn(type) is { } declared && ReferenceEquals(declared.Owner, type)
            && CompletedReturn(declared.Drop.ReturnType) is var returned && (Optional(returned) ?? returned) is TypeParameter;
    }

    private static string StepCall(string receiver, IMistType type, bool absentable, bool awaits)
    {
        var call = $"{receiver}{(absentable ? "?." : ".")}{ReturnStep}()";
        return !AwaitsReturnStep(type) ? call : awaits ? $"await {call}" : $"{call}.GetAwaiter().GetResult()";
    }

    private static string EndReturned(string call, IMistType type, IMistType returned, bool absentable)
    {
        var outer = unrolled;
        if(DeclaredReturn(type) is { Drop.Modifiers.IsClrProjected: true } && outer?.Contains(Definition(type)) == true)
        {
            return call;
        }

        unrolled = [.. outer ?? [], Definition(type)];
        try
        {
            return DropChain($"({call})", returned, absentable);
        }
        finally
        {
            unrolled = outer;
        }
    }

    private static IMistType? DropReturns(IMistType type)
    {
        return DeclaredReturn(type) is { } declared ? ReturnedFrom(declared.Owner, declared.Drop.ReturnType) : null;
    }

    private static IMistType ReturnedFrom(IMistType owner, IMistType returned)
    {
        return owner is ConstructedType constructed ? TypeSubstitution.ForReceiver(constructed).Apply(returned, interner: null) : returned;
    }

    private static (IMistType Owner, Method Drop)? DeclaredReturn(IMistType type)
    {
        for(var current = type; current is not null && Definition(current) is MemberType member;)
        {
            if(member.MethodsList.Find(method => method.Name == "Drop" && method.ParametersList.Count == 0) is { } drop)
            {
                return (current, drop);
            }

            current = !SynthesizesDrop(current) && member is ConcreteType { BaseType: { } parent }
                ? TypeSubstitution.ForReceiver(current as ConstructedType).Apply(parent, interner: null)
                : null;
        }

        return null;
    }
}