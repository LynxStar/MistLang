using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A conditional whose operand that may not run takes the value of a call yielding nothing, run as statements
/// in place of the expression C# would have evaluated: the operand sits inside the branch that runs it, where
/// <see cref="UnitHoisting"/> can put the call ahead of it. Answers the temporary holding the conditional's
/// value, or null where the value is not taken.
/// <para>
/// What runs before the branch is written where C# would have evaluated it, once. A logical chain nests its
/// links as <see cref="GuardChain"/> does. A conditional access reads its receiver twice and a <c>??=</c> its
/// target, so the planner stores what they are made of ahead of the lowering.
/// </para>
/// </summary>
internal static class ConditionalLowering
{
    [ThreadStatic]
    private static (Expression Choice, string Slot)? started;

    /// <summary>
    /// Declares the slot a discarded <c>??</c> or switch leaves the task it started in, empty where it selects one held elsewhere.
    /// </summary>
    public static IMistType DeclareStarted(Expression choice, string slot, CSharpWriter writer)
    {
        started = (choice, slot);
        var type = Present(choice.Type);
        writer.WriteLine($"{TypeNameEmitter.EmitInferable(type)}? {slot} = null;");
        return type;
    }

    private static IMistType Present(IMistType type)
    {
        return OptionalUnion.InnerType(TypeNameEmitter.Closed(type)) ?? type;
    }

    public static string? Emit(
        Expression expression, bool valued, CSharpWriter writer, DiagnosticBag diagnostics, bool location, bool readOnly,
        out string? selectedRelease, out string? construction, SelectionTarget? enclosing = null, UnitHoisting.ArgumentBinding? loan = null)
    {
        selectedRelease = valued && !location && LifetimeLowering.Active.ReleaseOfSelection(expression) == SelectedRelease.Conditional
            ? BodyEmitter.TemporaryName() : null;
        if(selectedRelease is not null)
        {
            writer.WriteLine($"bool {selectedRelease};");
        }

        BodyEmitter.RefuseSuspendedWrite(expression, diagnostics, lowered: true);
        BodyEmitter.RefuseSuspendedReceiver(expression, diagnostics);
        construction = null;
        if(!location && expression is CoalesceExpression choice && ConstructionLowering.Carries(TypeNameEmitter.Closed(choice.Type)))
        {
            return BodyEmitter.LowerConstructionCoalesce(choice, valued, writer, diagnostics, selectedRelease, out construction);
        }

        return expression switch
        {
            BinaryExpression chain => EmitLogical(chain, valued, writer, diagnostics),
            CoalesceExpression coalesce => location
                ? EmitCoalescedLocation(coalesce, writer, diagnostics, readOnly, enclosing ?? DeclareLocation(coalesce, writer, readOnly, loan))
                : EmitCoalesce(coalesce, valued, writer, diagnostics, selectedRelease),
            AssignmentExpression { IsCoalescing: false, Target: MemberAccessExpression access } assignment =>
                EmitConditionalReceiver(assignment, access.Receiver, valued, writer, diagnostics),
            AssignmentExpression assignment => EmitCoalescingAssignment(assignment, valued, writer, diagnostics),
            InvocationExpression { Receiver: MemberAccessExpression access } call =>
                EmitConditionalReceiver(call, access.Receiver, valued, writer, diagnostics),
            SwitchExpression switchExpression => EmitSwitch(switchExpression, valued, writer, diagnostics, readOnly, selectedRelease, out construction,
                location ? enclosing ?? DeclareLocation(switchExpression, writer, readOnly, loan) : null),
            _ => throw new InvalidOperationException($"ICE: no lowering for a conditional {expression.GetType().Name}."),
        };
    }

    private static string? EmitLogical(BinaryExpression chain, bool valued, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var result = valued ? BodyEmitter.TemporaryName() : null;
        var conjunction = chain.OperatorKind is BinaryOperatorKind.LogicalAnd;

        if(result is not null)
        {
            writer.WriteLine($"bool {result} = {(conjunction ? "false" : "true")};");
        }

        GuardChain.EmitNested(GuardChain.Split(chain, chain.OperatorKind), chain.OperatorKind, writer, diagnostics, () =>
        {
            if(result is not null)
            {
                writer.WriteLine($"{result} = {(conjunction ? "true" : "false")};");
            }
        });

        return result;
    }

    private static string? EmitCoalesce(
        CoalesceExpression coalesce, bool valued, CSharpWriter writer, DiagnosticBag diagnostics, string? selectedRelease)
    {
        if(!valued && !LifetimeLowering.Active.EndsAtStatement(coalesce))
        {
            EmitDiscardedCoalesce(coalesce, writer, diagnostics);
            return null;
        }

        var result = BodyEmitter.TemporaryName();
        var present = BodyEmitter.TemporaryName();

        writer.WriteLine($"{TypeNameEmitter.EmitInferable(coalesce.Type)} {result};");
        writer.Write("if (");
        BodyEmitter.EmitCoalesceTest(coalesce.Left, present, writer, diagnostics);
        writer.Append(")");
        writer.AppendLine();

        using(writer.Block())
        {
            writer.WriteLine($"{result} = {BodyEmitter.CoalescedPresent(coalesce, present)};");
            if(selectedRelease is not null)
            {
                AssignSelectedRelease(coalesce.Left, selectedRelease, writer);
            }
        }

        writer.WriteLine("else");

        using(writer.Block())
        {
            BodyEmitter.EmitSequenced(coalesce.Right, Assigning(result), writer, diagnostics, slot: coalesce.Type, selectedRelease: selectedRelease);
        }

        if(valued)
        {
            return result;
        }

        using var emission = EmissionDiagnostics.Enter(diagnostics, coalesce.Node);
        writer.WriteLine(DropInsertion.EndChain(result, coalesce.Type, blocking: true, dropsResult: EndedValues.OwesResult(coalesce), awaitsDrop: BodyEmitter.AwaitsValues));
        return null;
    }

    private static void EmitDiscardedCoalesce(CoalesceExpression coalesce, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var slot = StartedSlot(coalesce);
        var release = SelectedReleaseTest(coalesce.Left);
        if(release == "false" && BodyEmitter.IsClosedPresent(coalesce.Left.Type))
        {
            BodyEmitter.EmitSequenced(coalesce.Left, "_ = ", writer, diagnostics);
            return;
        }

        var present = release == "false" ? null : BodyEmitter.TemporaryName();
        writer.Write("if (");
        BodyEmitter.EmitCoalesceTest(coalesce.Left, present, writer, diagnostics);
        writer.Append(")");
        writer.AppendLine();

        if(present is not null)
        {
            using(writer.Block())
            {
                var type = coalesce.Left.Type;
                if(TaggedOptional.VoidArm(type) is null)
                {
                    type = Present(type);
                }

                using var emission = EmissionDiagnostics.Enter(diagnostics, coalesce.Left.Node);
                var ending = slot is null ? DropInsertion.EndChain(present, type, blocking: true, dropsResult: EndedValues.OwesResult(coalesce.Left), awaitsDrop: BodyEmitter.AwaitsValues) : $"{slot} = {present};";
                if(release == "true")
                {
                    writer.WriteLine(ending);
                }
                else
                {
                    writer.WriteLine($"if ({release})");
                    using(writer.Block())
                    {
                        writer.WriteLine(ending);
                    }
                }
            }

            writer.WriteLine("else");
        }

        using(writer.Block())
        {
            BodyEmitter.EmitSequenced(coalesce.Right, Starting(coalesce.Right, slot), writer, diagnostics);
        }
    }

    private static string? StartedSlot(Expression choice)
    {
        return started is var (declared, slot) && ReferenceEquals(declared, choice) ? slot : null;
    }

    private static string? Starting(Expression selected, string? slot)
    {
        if(slot is null)
        {
            return Discarding(selected);
        }

        started = (Operands.Unwrapped(selected), slot);
        return EndedValues.Discard(selected) is DiscardedLifetime.Scope ? $"{slot} = " : Discarding(selected);
    }

    internal static void AssignSelectedRelease(Expression value, string target, CSharpWriter writer)
    {
        writer.WriteLine($"{target} = {SelectedReleaseTest(value)};");
    }

    internal static string SelectedReleaseTest(Expression value)
    {
        return LifetimeLowering.Active.ReleaseOfSelection(value) switch
        {
            SelectedRelease.Always => "true",
            SelectedRelease.Conditional => UnitHoisting.ReplacementOf(Operands.Unwrapped(value))?.SelectedRelease
                ?? throw new InvalidOperationException("ICE: missing release condition for a selected value."),
            _ => "false",
        };
    }

    private static string EmitCoalescedLocation(CoalesceExpression coalesce, CSharpWriter writer, DiagnosticBag diagnostics, bool readOnly, SelectionTarget target)
    {
        writer.Write("if (");
        var present = BodyEmitter.EmitPresentLocation(coalesce, writer, diagnostics, readOnly);
        writer.Append(")");
        writer.AppendLine();

        using(writer.Block())
        {
            writer.WriteLine($"{target.Store(present, readOnly)};");
        }

        writer.WriteLine("else");

        using(writer.Block())
        {
            BodyEmitter.EmitSequencedLocation(coalesce.Right, target.Lead, writer, diagnostics, readOnly, target);
        }

        return target.Name;
    }

    private static string? EmitCoalescingAssignment(
        AssignmentExpression assignment, bool valued, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(assignment.Target is MemberAccessExpression { IsConditional: true } access)
        {
            var payload = OptionalUnion.InnerType(TypeNameEmitter.Closed(access.Receiver.Type));
            if(payload is not null && TypeNameEmitter.IsValueKind(payload))
            {
                // Preserve the original assignment target so the backend can reject a non-writable receiver.
                return EmitConditionalReceiver(assignment, access.Receiver, valued, writer, diagnostics);
            }

            EmitConditionalCoalescingAssignment(assignment, access, writer, diagnostics);
            return null;
        }

        if(BodyEmitter.IsClosedPresent(assignment.Target.Type))
        {
            writer.WriteLine($"_ = {BodyEmitter.Render(assignment.Target, diagnostics)};");
            return null;
        }

        if(BodyEmitter.TryLowerConstructionCoalescingAssignment(assignment, assignment.Target, writer, diagnostics))
        {
            return null;
        }

        using var storing = UnsafeReach.Storing(assignment.Target);
        var target = assignment.Target is LocalReferenceExpression local
            ? BodyEmitter.LocalSlot(local.Local)
            : BodyEmitter.Render(assignment.Target, diagnostics)
            ;

        writer.WriteLine($"if ({TaggedOptional.AbsenceTest(assignment.Target.Type, target)})");

        using(writer.Block())
        {
            if(UnitHoisting.DefersOnItsPath(assignment) || BodyEmitter.ReplaysLentReceiver(assignment))
            {
                var value = BodyEmitter.TemporaryName();
                BodyEmitter.EmitSequenced(assignment.Value, $"{TypeNameEmitter.EmitInferable(assignment.Target.Type)} {value} = ", writer, diagnostics,
                    slot: assignment.Target.Type);
                writer.WriteLine($"{target} = {value};");
            }
            else
            {
                BodyEmitter.EmitSequenced(assignment.Value, Assigning(target), writer, diagnostics, slot: assignment.Target.Type);
            }

            LifetimeLowering.EmitStoredFlags(assignment, writer);
        }

        return valued ? target : null;
    }

    private static void EmitConditionalCoalescingAssignment(
        AssignmentExpression assignment, MemberAccessExpression access, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var receiver = BodyEmitter.TemporaryName();
        writer.WriteLine($"if ({BodyEmitter.RenderAt(access.Receiver, BodyEmitter.RelationalPrecedence, diagnostics)} is {{ }} {receiver})");
        using(writer.Block())
        {
            var local = new LocalVariable(receiver, access.BoundReceiverType ?? OptionalUnion.InnerType(access.Receiver.Type) ?? access.Receiver.Type);
            var member = new MemberAccessExpression(access.Node, new LocalReferenceExpression(access.Receiver.Node, local),
                access.MemberName, access.Type, access.TypeArguments, member: access.Member);
            if(access.PresentType is { } present && BodyEmitter.IsClosedPresent(present))
            {
                writer.WriteLine($"_ = {BodyEmitter.Render(member, diagnostics)};");
                return;
            }

            if((access.Member is not FieldResult field || OptionalUnion.ContainsVoid(TypeNameEmitter.Closed(field.Field.Type)))
                && BodyEmitter.TryLowerConstructionCoalescingAssignment(assignment, member, writer, diagnostics))
            {
                return;
            }

            using var storing = UnsafeReach.Storing(member);
            var target = BodyEmitter.Render(member, diagnostics);
            var tested = OptionalUnion.InnerType(TypeNameEmitter.Closed(access.Type)) is { } inner && TypeNameEmitter.IsValueKind(inner)
                ? $"({TypeNameEmitter.EmitInferable(access.Type)}){target}" : target;
            writer.WriteLine($"if ({TaggedOptional.AbsenceTest(access.Type, tested)})");
            using(writer.Block())
            {
                BodyEmitter.EmitSequenced(assignment.Value, Assigning(target), writer, diagnostics, slot: access.Type);
            }
        }
    }

    private static string? EmitConditionalReceiver(
        Expression expression, Expression receiver, bool valued, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var result = valued ? BodyEmitter.TemporaryName() : null;

        if(result is not null)
        {
            var absent = expression is InvocationExpression conditional && UnknownUnions.Carrier(conditional.Type) is not null
                ? BodyEmitter.RenderAbsentCall(conditional, diagnostics) : "default";
            writer.WriteLine($"{TypeNameEmitter.EmitInferable(expression.Type)} {result} = {absent};");
        }

        if(expression is InvocationExpression call && BodyEmitter.NeedsConditionalBranch(call))
        {
            BodyEmitter.EmitConditionalBranch(call, writer, diagnostics, Assigning(result), call.Type);
            return result;
        }

        writer.WriteLine($"if ({BodyEmitter.RenderAt(receiver, BodyEmitter.RelationalPrecedence, diagnostics)} is not null)");

        using(writer.Block())
        {
            BodyEmitter.EmitSequenced(expression, Assigning(result), writer, diagnostics, branchTaken: true);
        }

        return result;
    }

    private static string? EmitSwitch(
        SwitchExpression switchExpression, bool valued, CSharpWriter writer, DiagnosticBag diagnostics, bool readOnly,
        string? selectedRelease, out string? construction, SelectionTarget? location)
    {
        var result = location?.Name;
        var slot = StartedSlot(switchExpression);
        var paired = valued && location is null && ConstructionLowering.Carries(TypeNameEmitter.Closed(switchExpression.Type));

        if(valued && location is null)
        {
            result = BodyEmitter.TemporaryName();
            if(paired)
            {
                writer.WriteLine($"({TypeNameEmitter.EmitInferable(switchExpression.Type)} Value, {ConstructionLowering.Runtime()}.State Constructed) {result};");
            }
            else
            {
                TypeNameEmitter.DeclareResult(switchExpression.Type, result, writer);
            }
        }

        BodyEmitter.EmitSwitchArms(switchExpression, emitResult, writer, diagnostics);
        construction = paired ? result : null;
        return paired ? $"{result}.Value" : result;

        void emitResult(SwitchArm arm)
        {
            if(location is { } target)
            {
                BodyEmitter.EmitSequencedLocation(arm.Result, target.Lead, writer, diagnostics, readOnly, target);
            }
            else
            {
                BodyEmitter.EmitSequenced(arm.Result, Assigning(result) ?? Starting(arm.Result, slot), writer, diagnostics,
                    slot: switchExpression.Type, selectedRelease: selectedRelease, constructionValue: paired);
            }
        }
    }

    internal static void EmitArms(
        SwitchExpression switchExpression, Action<SwitchArm, Action?> emitResult, CSharpWriter writer, DiagnosticBag diagnostics,
        Func<Expression, bool>? splitGuard = null, Action<Expression, Action, Action>? emitGuard = null)
    {
        using var patterns = LocalNames.EnterPatterns();
        if(BodyEmitter.SwitchOwns(switchExpression) || switchExpression.Arms.Any(arm => arm.Guard is { } guard && UnitHoisting.GuardNeedsStatements(guard))
            || (splitGuard is not null && switchExpression.Arms.Any(arm => arm.Guard is { } guard && splitGuard(guard))))
        {
            BodyEmitter.EmitSequentialArms(switchExpression, emitResult, writer, diagnostics, splitGuard, emitGuard);
            return;
        }

        writer.Write("switch (");
        var storage = BodyEmitter.EmitSwitchSubject(switchExpression, 0, writer, diagnostics, out var live);
        writer.Append(")");
        writer.AppendLine();

        using(writer.Block())
        {
            foreach(var arm in PackTuplePatterns.Reached(switchExpression))
            {
                writer.Write("case ");
                BodyEmitter.EmitArmTest(arm, switchExpression, storage, writer, diagnostics, live);
                writer.Append(":");
                writer.AppendLine();

                using(writer.Block())
                {
                    emitResult(arm, null);
                    writer.WriteLine("break;");
                }
            }

            writer.WriteLine("default:");
            writer.Indent();
            writer.WriteLine($"throw new {TypeNames.Of("System.Runtime.CompilerServices.SwitchExpressionException")}();");
            writer.Dedent();
        }
    }

    private static SelectionTarget DeclareLocation(Expression expression, CSharpWriter writer, bool readOnly, UnitHoisting.ArgumentBinding? loan)
    {
        var result = BodyEmitter.TemporaryName();
        if(loan is not null)
        {
            writer.WriteLine($"scoped {BorrowedCarrier.Type(loan.Type, readOnly)} {result} = default;");
            return new SelectionTarget(result, loan.Type, loan);
        }

        var type = TypeNameEmitter.EmitInferable(expression.Type);
        writer.WriteLine($"scoped {RefKeywords.For(true, readOnly)}{type} {result} = ref {TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.NullRef<{type}>();");
        return new SelectionTarget(result, expression.Type, null);
    }

    private static string? Assigning(string? target)
    {
        return target is null ? null : $"{target} = ";
    }

    private static string? Discarding(Expression result)
    {
        return LifetimeLowering.Active.EndsAtStatement(result)
            || result is InvocationExpression or AssignmentExpression or CompoundAssignmentExpression or SwapExpression or ReplaceExpression
                or SwitchExpression or CoalesceExpression
                ? null : "_ = ";
    }
}