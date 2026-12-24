using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static (string Binding, string? Borrowed, Expression? Location, Reach Reach)? CapturedMethodGroup(FunctionReferenceExpression reference)
    {
        if(reference.Receiver is not { } receiver || BaseMembers.Of(reference) is not { } reach
            || !BaseMembers.UsesConstraint(receiver.Type, reach))
        {
            return null;
        }

        if(Unlocated(receiver) is LocalReferenceExpression local
            && CapturedReceivers.TargetBox(local.Local) is var (box, borrowed))
        {
            return borrowed ? ($"{box}.BindBorrowed", LocalRead(local), null, reach) : ($"{box}.Bind", null, null, reach);
        }

        return BindsCapturedLocation(receiver)
            ? ($"{CapturedReceivers.BoxType(receiver.Type)}.BindLocation", null, receiver, reach)
            : null;
    }

    internal static bool BindsCapturedLocation(Expression receiver)
    {
        return CapturedReceivers.ValueCapableParameter(receiver.Type) && IsDirectLocation(Unlocated(receiver));
    }

    private static bool EmitCapturedMethodGroup(
        FunctionReferenceExpression reference, CSharpWriter writer, DiagnosticBag diagnostics, string? unitFunction = null)
    {
        if(CapturedMethodGroup(reference) is not var (binding, borrowed, location, reach))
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
        if(location is not null)
        {
            writer.Append("in ");
            if(!EmitTrackedReceiverLocation(location, writer, diagnostics, readOnly: true))
            {
                EmitLocation(location, writer, diagnostics, readOnly: true);
            }

            writer.Append(", ");
        }
        else if(borrowed is not null)
        {
            writer.Append($"{borrowed}, ");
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
        if(assignment.IsCoalescing || ProgramAnalysis.Packing.PackedConversions.FieldOf(assignment.Target) is not null || !RebindsCapturedStorage(assignment.Target))
        {
            return false;
        }

        var target = Unlocated(assignment.Target);
        if(target is LocalReferenceExpression { Local: var local } && CapturedReceivers.TargetBox(local) is (var box, false))
        {
            writer.Append($"{box}.Rebind(");
        }
        else if(target is LocalReferenceExpression { Local: var alias })
        {
            writer.Append($"{CapturedReceivers.BoxType(alias)}.Rebind(ref {LocalNames.Of(alias)}, ");
        }
        else if(CapturedReceivers.ArrayRebindLocation(target) is { } element)
        {
            writer.Append($"{CapturedReceivers.BoxType(element.Type)}.RebindElement(");
            EmitArrayLocation(element, writer, diagnostics);
            writer.Append(", ");
        }
        else
        {
            writer.Append($"{CapturedReceivers.BoxType(assignment.Target.Type)}.Rebind(ref ");
            EmitLocation(assignment.Target, writer, diagnostics);
            writer.Append(", ");
        }

        EmitEntering(assignment.Value, assignment.Target.Type, writer, diagnostics);
        writer.Append(")");
        return true;
    }

    internal static bool RebindsCapturedStorage(Expression target)
    {
        var location = Unlocated(target);
        if(location is LocalReferenceExpression { Local: var local })
        {
            return CapturedReceivers.TargetBox(local) is (_, false) || (!LocalNames.HasCell(local) && CapturedReceivers.CanRebindByRef(local));
        }

        return CapturedReceivers.ArrayRebindLocation(location) is not null
            || (CapturedReceivers.CanTrackStorage(target.Type) && CanRebindCapturedLocation(location) && IsDirectLocation(location));
    }

    private static bool CanRebindCapturedLocation(Expression location)
    {
        return location switch
        {
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsReadonly: false } }
                or FieldReferenceExpression { Field.Modifiers.IsReadonly: false }
                or InvocationExpression { Signature.Modifiers: { IsRef: true, ReturnsReadonlyRef: false } }
                or IndexExpression { Indexer.Modifiers: { IsRef: true, ReturnsReadonlyRef: false } } => true,
            IndexExpression { Indexer: null, Slice: null } index
                => SlotLift.Definition(Unaliased(TypeNameEmitter.Closed(index.Receiver.Type))).FullyQualifiedName == WellKnownTypes.Span.FullyQualifiedName,
            _ => false,
        };
    }

    private static bool EmitTrackedArgument(Expression argument, Parameter? parameter, Method? callee, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        return parameter is not null && CapturedReceivers.NeedsSharedStorage(parameter, argument.Type, callee?.Modifiers.IsRef == true)
            && EmitTrackedReceiverLocation(argument, writer, diagnostics, parameter.Modifier.IsReadonly);
    }

    private static bool EmitTrackedReceiverLocation(Expression receiver, CSharpWriter writer, DiagnosticBag diagnostics, bool readOnly)
    {
        if(UnitHoisting.Substitution(receiver) is not null)
        {
            return false;
        }

        if(CapturedReceivers.ArrayLocation(receiver, throughArgument: true) is { } element)
        {
            EmitTrackedArrayLocation(element, writer, diagnostics, readOnly);
            return true;
        }

        var field = WrittenStatic.Of(Unlocated(receiver)) switch
        {
            MemberAccessExpression { IsConditional: false, Member: FieldResult } reached => reached,
            FieldReferenceExpression { Field.DeclaringType: { } declaring } implicitField => new MemberAccessExpression(
                implicitField.Node, new ThisExpression(implicitField.Node, OpenSelf(EnclosingType ?? declaring)), implicitField.Field.Name, implicitField.Type,
                member: new FieldResult(implicitField.Field, declaring, [])),
            _ => null,
        };
        if(field?.Member is not FieldResult { Field: var member })
        {
            return false;
        }

        var readOnlyField = member.Modifiers.IsReadonly || member.DeclaringType?.Modifiers.IsReadonly == true;
        if(member.Modifiers.IsStatic)
        {
            writer.Append($"{CapturedReceivers.BoxType(field.Type)}.TrackStaticField(static () => ref ");
            if(readOnlyField)
            {
                writer.Append($"{TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in ");
            }

            EmitExpression(receiver, writer, diagnostics);
            writer.Append(readOnlyField ? "))" : ")");
            return true;
        }

        var owner = field.Receiver;
        var type = TypeNameEmitter.Closed(owner.Type);
        var structure = CapturedReceivers.HasValueStorage(type);
        if(structure ? !IsDirectLocation(Unlocated(owner)) : !TypeNameEmitter.IsReferenceKind(type))
        {
            return false;
        }

        var name = TemporaryName();
        var ownerType = TypeNameEmitter.Emit(type);
        var method = structure ? "TrackStructField" : "TrackClassField";
        writer.Append($"{CapturedReceivers.BoxType(field.Type)}.{method}<{ownerType}>(");
        if(structure)
        {
            writer.Append("in ");
            if(!EmitTrackedReceiverLocation(owner, writer, diagnostics, readOnly: true))
            {
                EmitLocation(owner, writer, diagnostics, readOnly: true);
            }
        }
        else
        {
            EmitExpression(owner, writer, diagnostics);
        }

        var access = UnsafeReach.Access(field, () => name) ?? $"{name}.{IdentifierSpelling.Of(member.Name)}";
        if(readOnlyField)
        {
            access = $"{TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in {access})";
        }

        writer.Append($", static ({(structure ? "ref " : "")}{ownerType} {name}) => ref {access})");
        return true;
    }

    private static IMistType OpenSelf(IMistType enclosing)
    {
        return enclosing is MemberType definition ? RespelledGroups.OpenOwner(definition) : enclosing;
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