using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Storage;

internal enum CallAdaptation
{
    Direct,
    RuntimeType,
    FormatArgument,
    HashArgument,
    CompileRegex,
    RegexPattern,
    Match,
    FullMatch,
    Identity,
    CollectResults,
    UnwrapWinner,
    FormatReceiver,
    InvariantCase,
    InvariantProvider,
    FormatConsoleValue,
    InvariantSort,
}

internal static class CallAdaptations
{
    private static readonly CsNamed Boolean = new("System", "Boolean");
    private static readonly CsNamed Text = new("System", "String");
    private static readonly CsNamed Integer = new("System", "Int32");
    private static readonly CsNamed Object = new("System", "Object");

    public static CallAdaptation Choose(MethodKey key, CsSignature signature)
    {
        var method = key.Declaration;
        if(!key.Arguments.IsEmpty || signature.RefResult || method.ParametersList.Exists(parameter => parameter.Modifier.IsRef))
        {
            return CallAdaptation.Direct;
        }

        var result = signature.Result?.RuntimeType;
        if(method.DeclaringBlock is { Assembly.Kind: MistAssemblyKind.Standard, ResolvedReceiverType: UnknownType }
            && signature.Parameters is [var receiver] && receiver.RuntimeType == Object)
        {
            return method.Name switch
            {
                "ToString" when result == Text => CallAdaptation.FormatArgument,
                "GetHashCode" when result == Integer => CallAdaptation.HashArgument,
                _ => CallAdaptation.Direct,
            };
        }

        if(!signature.External || method.DeclaringType is not { Assembly.Kind: MistAssemblyKind.Standard or MistAssemblyKind.Ambient } owner)
        {
            return CallAdaptation.Direct;
        }

        if(!signature.Static && method.Name == "ToString" && signature.Parameters.IsEmpty && result == Text && method is not MemberBody)
        {
            return CallAdaptation.FormatReceiver;
        }

        if(owner is not { Assembly.Kind: MistAssemblyKind.Standard, DeclaringType: null, NamespaceName: "Standard" })
        {
            return CallAdaptation.Direct;
        }

        if(TypeClasses.IsRegex(owner) && !signature.Static)
        {
            return (method, signature.Parameters) switch
            {
                (Constructor, [var pattern]) when pattern.RuntimeType == Text => CallAdaptation.CompileRegex,
                (MemberBody { Origin: Property { Name: "Pattern" } }, []) when result == Text => CallAdaptation.RegexPattern,
                ({ Name: "IsMatch" }, [var input]) when input.RuntimeType == Text && result == Boolean => CallAdaptation.Match,
                ({ Name: "IsFullMatch" }, [var input]) when input.RuntimeType == Text && result == Boolean => CallAdaptation.FullMatch,
                _ => CallAdaptation.Direct,
            };
        }

        if(TypeClasses.Is(owner, WellKnownTypes.TaskGeneric) && signature.Static && signature.Parameters is [CsArray tasks]
            && Representation.SameType(tasks.Element, signature.Owner))
        {
            return method.Name switch
            {
                "WhenAny" when result is not null && Representation.SameType(result, signature.Owner) => CallAdaptation.UnwrapWinner,
                "WhenAll" when result is CsConstructed { Arguments: [CsArray] } => CallAdaptation.CollectResults,
                _ => CallAdaptation.Direct,
            };
        }

        return (ClassType.Unprojected(owner)?.Name, method.Name, signature.Static, signature.Parameters) switch
        {
            ("Type", "Of", true, [var input]) when method.Modifiers.IsIntrinsic && input.RuntimeType == Object && result == signature.Owner =>
                CallAdaptation.RuntimeType,
            (_, "Clone", false, []) when TypeClasses.IsPrimitive(owner) && result == signature.Owner => CallAdaptation.Identity,
            ("String", "ToUpper" or "ToLower", false, []) when result == Text => CallAdaptation.InvariantCase,
            ("Convert", "ToInt32", true, [var input]) when input.RuntimeType == Text && result == Integer => CallAdaptation.InvariantProvider,
            ("Console", "WriteLine" or "Write", true, [var value]) when value.RuntimeType == Object && result is CsVoid => CallAdaptation.FormatConsoleValue,
            ("List<>", "Sort", false, []) when result is CsVoid => CallAdaptation.InvariantSort,
            _ => CallAdaptation.Direct,
        };
    }
}