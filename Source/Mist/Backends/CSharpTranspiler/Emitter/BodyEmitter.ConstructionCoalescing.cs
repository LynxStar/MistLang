using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitConstructionCoalesce(CoalesceExpression coalesce, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var present = TemporaryName();
        var state = TemporaryName();
        writer.Append("(");
        EmitConstructionCoalesceTest(coalesce.Left, present, state, writer, diagnostics);
        writer.Append(" ? ");
        EmitConstructionPresent(coalesce, present, state, writer);
        writer.Append(" : ");
        EmitConstructionValue(coalesce.Right, coalesce.Type, writer, diagnostics);
        writer.Append(")");
    }

    private static void EmitConstructionCoalesceTest(
        Expression left, string present, string state, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        EmitConstructionValue(left, left.Type, writer, diagnostics);
        var pattern = TaggedOptional.VoidArm(left.Type) is { } tag ? $"{{ Is{tag}: false }}" : "{ }";
        writer.Append($" is ({pattern} {present}, var {state})");
    }

    private static void EmitConstructionPresent(CoalesceExpression coalesce, string present, string state, CSharpWriter writer)
    {
        writer.Append($"{ConstructionLowering.Runtime()}.Read<{TypeNameEmitter.Emit(coalesce.Type)}>({CoalescedPresent(coalesce, present)}, {state})");
    }

    internal static string? LowerConstructionCoalesce(
        CoalesceExpression coalesce, bool valued, CSharpWriter writer, DiagnosticBag diagnostics,
        string? selectedRelease, out string? construction)
    {
        var present = TemporaryName();
        var state = TemporaryName();
        var ends = !valued && LifetimeLowering.Active.EndsAtStatement(coalesce);
        var result = valued || ends ? TemporaryName() : null;
        construction = valued ? result : null;
        if(result is not null)
        {
            writer.WriteLine($"({TypeNameEmitter.EmitInferable(coalesce.Type)} Value, {ConstructionLowering.Runtime()}.State Constructed) {result};");
        }

        writer.Write("if (");
        EmitConstructionCoalesceTest(coalesce.Left, present, state, writer, diagnostics);
        writer.Append(")");
        writer.AppendLine();

        using(writer.Block())
        {
            if(result is not null)
            {
                writer.Write($"{result} = ");
                EmitConstructionPresent(coalesce, present, state, writer);
                writer.Append(";");
                writer.AppendLine();

                if(selectedRelease is not null)
                {
                    ConditionalLowering.AssignSelectedRelease(coalesce.Left, selectedRelease, writer);
                }
            }
            else
            {
                var release = ConditionalLowering.SelectedReleaseTest(coalesce.Left);
                if(release != "false")
                {
                    using var emission = EmissionDiagnostics.Enter(diagnostics, coalesce.Left.Node);
                    var payload = CoalescedPresent(coalesce, present);
                    var type = OptionalUnion.InnerType(Unaliased(TypeNameEmitter.Closed(coalesce.Left.Type)))
                        ?? (payload == present ? coalesce.Left.Type : coalesce.Type);
                    var ending = DropInsertion.EndChain(payload, type, blocking: true, state);
                    writer.WriteLine($"if ({state}{(release == "true" ? "" : $" && {release}")}) {{ {ending} }}");
                }
            }
        }

        writer.WriteLine("else");
        using(writer.Block())
        {
            EmitSequenced(coalesce.Right, result is null ? DiscardedResult.Lead(coalesce.Right) : $"{result} = ",
                writer, diagnostics, slot: coalesce.Type, selectedRelease: selectedRelease, constructionValue: result is not null);
        }

        if(ends)
        {
            using var emission = EmissionDiagnostics.Enter(diagnostics, coalesce.Node);
            var ending = DropInsertion.EndChain($"{result}.Value", coalesce.Type, blocking: true, $"{result}.Constructed");
            writer.WriteLine($"if ({result}.Constructed) {{ {ending} }}");
        }

        return valued ? $"{result}.Value" : null;
    }

    internal static bool TracksCoalescingTarget(Expression target)
    {
        return (CoalescingSetter(target) is { } member && ConstructionLowering.TracksSetterReceiver(member))
            || MayWriteConstructedContents(target)
            || AbsorbedStorage.Written(target) is not null
            || (ConstructionLowering.Carries(TypeNameEmitter.Closed(target.Type))
                && target is LocalReferenceExpression or FieldReferenceExpression or MemberAccessExpression { Member: FieldResult }
                    or IndexExpression { Indexer: null, Slice: null });
    }

    internal static object? CoalescingSetter(Expression target)
    {
        return AsyncAccessors.Member(target) is { } member && ConstructionLowering.AcceptsSetterState(member)
            && !AsyncAccessors.UsesStorage(target) && AbsorbedStorage.Written(target) is null ? member : null;
    }

    private static bool TryEmitCoalescingSetter(AssignmentExpression assignment, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var target = assignment.Target;
        if(CoalescingSetter(target) is not { } member)
        {
            return false;
        }

        var value = RenderConstructionValue(assignment.Value, target.Type, diagnostics);
        if(!WithBoxedAccessorReceiver(target, member, writer, diagnostics, emit))
        {
            emit(ShareAccessorReceiver(AccessorReceiverState(target, diagnostics)));
        }

        return true;

        void emit(string? state)
        {
            writer.Append($"{RenderSetterLocation(target, diagnostics)} ??= ");
            writer.Append(StagedSetterArgument(value, ConstructionLowering.SetterKey(member), state));
        }
    }

    internal static bool TryLowerConstructionCoalescingAssignment(
        AssignmentExpression assignment, Expression target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(target is MemberAccessExpression { IsConditional: true })
        {
            return false;
        }

        if(CoalescingSetter(target) is { } member)
        {
            if(target is IndexExpression { FromEnd: not null } index && !UnitHoisting.HoldsPosition(index))
            {
                target = CaptureCoalescingIndex(index, writer, diagnostics);
            }

            var current = RenderConstructionValue(target, target.Type, diagnostics);
            writer.WriteLine($"if ({TaggedOptional.AbsenceTest(target.Type, $"{current}.Value")})");
            using(writer.Block())
            {
                var argument = TemporaryName();
                EmitSequenced(assignment.Value, $"var {argument} = ", writer, diagnostics, slot: target.Type, constructionValue: true);
                writer.Write("_ = ");
                EmitConstructedSetterAt(assignment, target, argument, ConstructionLowering.SetterKey(member),
                    ConstructionLowering.TracksSetterReceiver(member), writer, diagnostics);
                writer.Append(";");
                writer.AppendLine();
                LifetimeLowering.EmitStoredFlags(assignment, writer);
            }

            return true;
        }

        if(!TracksCoalescingTarget(target)
            || ConstructedLocation(target, RenderLocation(target, diagnostics), diagnostics) is not { } location)
        {
            return false;
        }

        var runtime = ConstructionLowering.Runtime();
        if(!blockingAwaits && ContainsAwait(assignment.Value))
        {
            var (capture, replayed, _) = ReplayConstructionLocation(target, location, diagnostics);
            if(capture is not null)
            {
                writer.WriteLine($"_ = {capture};");
            }

            location = replayed;
        }
        else
        {
            var held = TemporaryName();
            writer.WriteLine($"var {held} = {location};");
            location = held;
        }

        writer.WriteLine($"if ({TaggedOptional.AbsenceTest(target.Type, $"{location}.Value")})");

        using(writer.Block())
        {
            var result = TemporaryName();
            EmitSequenced(assignment.Value, $"var {result} = ", writer, diagnostics, slot: target.Type, constructionValue: true);
            var end = ConstructionLowering.Carries(TypeNameEmitter.Closed(target.Type)) ? ConstructionRelease(target.Type) : "null";
            writer.WriteLine($"_ = {runtime}.TakeInto({result}, {location}, {end});");
            LifetimeLowering.EmitStoredFlags(assignment, writer);
        }

        return true;
    }

    private static IndexExpression CaptureCoalescingIndex(IndexExpression index, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var parameter = index.FromEnd!.ParameterType;
        var argument = RenderAccessorIndexArgument(index, parameter, diagnostics);
        var offset = TemporaryName();
        writer.WriteLine($"var {offset} = {ResolveAccessorIndex(index, argument, diagnostics)};");
        var savedIndex = new LocalReferenceExpression(index.Index.Node, new LocalVariable(offset, parameter));
        return new IndexExpression(index.Node, index.Receiver, savedIndex, index.Type)
        {
            Indexer = index.Indexer,
            ParameterType = parameter,
            ReceiverPath = index.ReceiverPath,
            Captures = index.Captures,
        };
    }
}