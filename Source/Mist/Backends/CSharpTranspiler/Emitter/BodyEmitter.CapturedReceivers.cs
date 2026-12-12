using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static (string Binding, string? LocalArgument, IndexExpression? Element, Reach Reach)? CapturedMethodGroup(FunctionReferenceExpression reference)
    {
        if(reference.Receiver is not { } receiver || BaseMembers.Of(reference) is not { } reach
            || !BaseMembers.UsesConstraint(receiver.Type, reach))
        {
            return null;
        }

        if(Unlocated(receiver) is LocalReferenceExpression local)
        {
            if(CapturedReceivers.TargetBox(local.Local) is var (box, borrowed))
            {
                return borrowed ? ($"{box}.BindBorrowed", LocalRead(local), null, reach) : ($"{box}.Bind", null, null, reach);
            }

            if(CapturedReceivers.HasTrackedArrayLocation(local.Local))
            {
                return ($"{CapturedReceivers.BoxType(local.Local)}.BindLocation", $"in {LocalRead(local)}", null, reach);
            }
        }

        return CapturedReceivers.ArrayLocation(receiver) is { } element
            ? ($"{CapturedReceivers.BoxType(receiver.Type)}.BindElement", null, element, reach)
            : null;
    }

    private static bool EmitCapturedMethodGroup(
        FunctionReferenceExpression reference, CSharpWriter writer, DiagnosticBag diagnostics, string? unitFunction = null)
    {
        if(CapturedMethodGroup(reference) is not var (binding, localArgument, element, reach))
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
        writer.Append($"{binding}<{function}>(");
        if(element is not null)
        {
            EmitArrayLocation(element, writer, diagnostics);
            writer.Append(", ");
        }
        else if(localArgument is not null)
        {
            writer.Append($"{localArgument}, ");
        }

        writer.Append($"{constrained} => {structure}, {value} => {target})");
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
        if(assignment.IsCoalescing)
        {
            return false;
        }

        if(assignment.Target is LocalReferenceExpression { Local: var local } && CapturedReceivers.TargetBox(local) is (var box, false))
        {
            writer.Append($"{box}.Rebind(");
        }
        else if(assignment.Target is LocalReferenceExpression { Local: var alias } && CapturedReceivers.CanRebindByRef(alias))
        {
            writer.Append($"{CapturedReceivers.BoxType(alias)}.Rebind(ref {LocalNames.Of(alias)}, ");
        }
        else if(CapturedReceivers.ArrayLocation(assignment.Target) is { } element
            && SlotReads.Holdings(element.Type).Any(closing => closing.Definition is AbstractType && SlotBases.Asked(closing) is not null))
        {
            writer.Append($"{CapturedReceivers.BoxType(element.Type)}.RebindElement(");
            EmitArrayLocation(element, writer, diagnostics);
            writer.Append(", ");
        }
        else
        {
            return false;
        }

        EmitEntering(assignment.Value, assignment.Target.Type, writer, diagnostics);
        writer.Append(")");
        return true;
    }

    private static bool EmitTrackedArgument(Expression argument, Parameter? parameter, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(parameter is null || !CapturedReceivers.NeedsSharedStorage(parameter)
            || CapturedReceivers.ArrayLocation(argument, throughArgument: true) is not { } element)
        {
            return false;
        }

        EmitTrackedArrayLocation(element, writer, diagnostics);
        return true;
    }

    private static void EmitTrackedArrayLocation(IndexExpression element, CSharpWriter writer, DiagnosticBag diagnostics, bool readOnly = false)
    {
        var method = readOnly ? "TrackReadonlyElement" : "TrackElement";
        writer.Append($"{CapturedReceivers.BoxType(element.Type)}.{method}(");
        EmitArrayLocation(element, writer, diagnostics);
        writer.Append(")");
    }

    private static void EmitArrayLocation(IndexExpression element, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        EmitExpression(element.Receiver, writer, diagnostics);
        writer.Append(", ");
        EmitEntering(element.Index, element.ParameterType, writer, diagnostics);
    }
}