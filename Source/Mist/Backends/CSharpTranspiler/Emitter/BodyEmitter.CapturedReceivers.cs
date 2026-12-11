using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static (string Box, Reach Reach)? CapturedMethodGroup(FunctionReferenceExpression reference)
    {
        if(reference.Receiver is not { } receiver || Unlocated(receiver) is not LocalReferenceExpression local
            || CapturedReceivers.Box(local.Local) is not { } box || Based(reference) is not { } reach
            || !BaseMembers.UsesConstraint(receiver.Type, reach))
        {
            return null;
        }

        return (box, reach);
    }

    private static bool EmitCapturedMethodGroup(
        FunctionReferenceExpression reference, CSharpWriter writer, string? unitFunction = null)
    {
        if(CapturedMethodGroup(reference) is not var (box, reach))
        {
            return false;
        }

        var type = (MemberType)reach.Closing.Definition;
        var name = SlotBases.Forwarder(type, reach.Member) + EmitTypeArguments(reference.TypeArguments, reference.Method.TypeParametersList);
        var constrained = TemporaryName();
        var value = TemporaryName();
        var cast = $"(({SlotBases.Spelled(reach.Closing)})(object){value})";
        var function = unitFunction ?? TypeNameEmitter.Emit(reference.Type);
        var marker = BaseMembers.MarkerArgument(reach);
        var structure = callThrough($"{constrained}.Value");
        var respelled = unitFunction is not null || RespelledGroups.Applies(reference);
        var target = respelled ? callThrough(cast) : $"{cast}.{name}";

        // Keep a method group so a projected CLR parameter can supply a nominal delegate type.
        writer.Append($"{box}.Bind<{function}>({constrained} => {structure}, {value} => {target})");
        if(unitFunction is null)
        {
            writer.Append(".Invoke");
        }

        return true;

        string callThrough(string target)
        {
            var arguments = Enumerable.Range(0, ((IFunctionType)reference.Type).ParameterTypes.Count).Select(_ => TemporaryName()).ToList();
            var supplied = RespelledGroups.Arguments(reference, arguments, target, reference.Receiver!.Type);
            var passed = string.Join(", ", marker is null ? supplied : new[] { marker }.Concat(supplied));
            var call = $"{target}.{name}({passed})";
            if(AsyncPromotion.IsPromoted(reference.Method))
            {
                call += ".GetAwaiter().GetResult()";
            }

            var parameters = string.Join(", ", arguments);
            return unitFunction is null
                ? $"({parameters}) => {call}"
                : $"({parameters}) => {{ {call}; return Standard.Void.Instance; }}";
        }
    }
}