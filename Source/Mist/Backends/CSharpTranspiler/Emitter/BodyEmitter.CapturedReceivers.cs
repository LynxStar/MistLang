using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static (string Box, Reach Reach)? CapturedMethodGroup(FunctionReferenceExpression reference)
    {
        if(reference.Receiver is not { } receiver || Unlocated(receiver) is not LocalReferenceExpression local
            || CapturedReceivers.TargetBox(local.Local) is not { } box || BaseMembers.Of(reference) is not { } reach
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

        var constrained = TemporaryName();
        var value = TemporaryName();
        var function = unitFunction ?? TypeNameEmitter.Emit(reference.Type);
        var (structure, target) = SlotBases.Has((MemberType)reach.Closing.Definition)
            ? ForwardedGroup(reference, reach, $"{constrained}.Value", value, unitFunction is not null)
            : (RespelledGroups.BoundLambda(reference, $"{constrained}.Value", reference.Receiver!.Type, unitFunction is not null),
                RespelledGroups.BoundLambda(reference, value, reference.Receiver!.Type, unitFunction is not null));

        // Keep a method group so a projected CLR parameter can supply a nominal delegate type.
        writer.Append($"{box}.Bind<{function}>({constrained} => {structure}, {value} => {target})");
        if(unitFunction is null)
        {
            writer.Append(".Invoke");
        }

        return true;
    }

    private static (string Structure, string Reference) ForwardedGroup(
        FunctionReferenceExpression reference, Reach reach, string location, string value, bool unitResult)
    {
        var type = (MemberType)reach.Closing.Definition;
        var name = SlotBases.Forwarder(type, reach.Member) + EmitTypeArguments(reference.TypeArguments, reference.Method.TypeParametersList);
        var cast = $"(({SlotBases.Spelled(reach.Closing)})(object){value})";
        var marker = BaseMembers.MarkerArgument(reach);
        return (callThrough(location), unitResult || RespelledGroups.Applies(reference) ? callThrough(cast) : $"{cast}.{name}");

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
            return unitResult
                ? $"({parameters}) => {{ {call}; return Standard.Void.Instance; }}"
                : $"({parameters}) => {call}";
        }
    }

    private static bool EmitCapturedRebind(AssignmentExpression assignment, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(assignment.IsCoalescing || assignment.Target is not LocalReferenceExpression { Local: var local })
        {
            return false;
        }

        if(CapturedReceivers.TargetBox(local) is { } box)
        {
            writer.Append($"{box}.Rebind(");
        }
        else if(CapturedReceivers.CanRebindByRef(local))
        {
            writer.Append($"{CapturedReceivers.BoxType(local)}.Rebind(ref {LocalNames.Binding(local)}, ");
        }
        else
        {
            return false;
        }

        EmitEntering(assignment.Value, local.Type, writer, diagnostics);
        writer.Append(")");
        return true;
    }
}