using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class ConstructionDispatch
{
    [ThreadStatic]
    private static HashSet<Method>? constrainedCalls;

    public static void Record(InvocationExpression call, Method method)
    {
        if(Owner(call) is not null)
        {
            _ = (constrainedCalls ??= new(ReferenceEqualityComparer.Instance)).Add(method.SourceDeclaration ?? method);
        }
    }

    public static void Reset()
    {
        constrainedCalls = null;
    }

    public static bool HasConstrainedCalls(Method method)
    {
        return constrainedCalls?.Contains(method.SourceDeclaration ?? method) == true;
    }

    public static IMistType? Owner(InvocationExpression call)
    {
        if(call.Receiver is not MemberAccessExpression { IsConditional: false, Receiver.Type: TypeParameter parameter }
            || call.Method is not { DeclaringType: AbstractType owner, Modifiers.IsStatic: false })
        {
            return null;
        }

        return AbstractDispatch.Bounds(parameter).Select(bound =>
            ReferenceEquals(bound, owner) ? bound : SlotReads.Closing(bound, owner)
                ?? ConversionClassifier.ClosingsOf(bound, owner).FirstOrDefault()).FirstOrDefault(bound => bound is not null);
    }

    public static string Name(Method method)
    {
        return "ǀConstrained_" + (AbstractDispatch.DistinctName(method) ?? method.Name).TrimStart('@');
    }

    public static void EmitReferenceLinks(Method method, CSharpWriter writer)
    {
        for(var index = 0; index < method.ParametersList.Count; index++)
        {
            if(ConstructionLowering.RefParameter(method.ParametersList[index]) is { } flag)
            {
                writer.WriteLine($"{ConstructionLowering.CallParameter}.Link({index}, ref {flag});");
            }
        }
    }

    public static void EmitConstrainedMethod(Method method, string prefix, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var contract = TypeNameEmitter.Emit(RespelledGroups.OpenOwner(method.DeclaringType!));
        var runtime = ConstructionLowering.Runtime();
        var call = ConstructionLowering.CallParameter;
        var leading = $"ref ǀSelf ǀreceiver, ǀSelf ǀcaptured, {runtime}.State ǀreceiverState, {runtime}.Call {call}";
        var signature = MethodEmitter.EmitSignature(method, diagnostics, Name(method),
            leadingParameter: leading, trackConstruction: true, leadingTypeParameter: "ǀSelf");
        var target = MethodEmitter.EmitSignature(method, diagnostics, out var targetName);
        var result = AbstractDispatch.Returning(target);
        var arguments = AbstractDispatch.DefaultArguments(method);
        writer.WriteLine($"internal {prefix}static {signature}");
        writer.Indent();
        writer.WriteLine($"where ǀSelf : {contract}");
        foreach(var constraint in MethodEmitter.ConstraintLines(method))
        {
            writer.WriteLine(constraint);
        }

        writer.Dedent();
        using(writer.Block())
        {
            EmitReferenceLinks(method, writer);
            writer.WriteLine("var byLocation = typeof(ǀSelf).IsValueType;");
            writer.WriteLine($"using var ǀdispatch = new {runtime}.DispatchScope(byLocation ? {call}.WithReceiver(ǀreceiverState) : {call}.WithBoxedReceiver(ǀcaptured));");
            writer.WriteLine("if (!byLocation)");
            using(writer.Block())
            {
                writer.WriteLine($"{result}(({contract})ǀcaptured).{targetName}({arguments});");
                if(result.Length == 0)
                {
                    writer.WriteLine("return;");
                }
            }

            writer.WriteBlankLine();
            writer.WriteLine($"{result}ǀreceiver.{targetName}({arguments});");
        }

        writer.WriteBlankLine();
    }
}