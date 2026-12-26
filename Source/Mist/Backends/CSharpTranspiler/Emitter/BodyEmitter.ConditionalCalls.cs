using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static bool NeedsConditionalBranch(InvocationExpression call)
    {
        return call.Receiver is MemberAccessExpression { IsConditional: true, Receiver: var receiver }
            && (TaskResult.Dropped(call) is not null || TaggedOptional.VoidArm(receiver.Type) is not null || UnsafeReach.RefusesConditional(call) || CompletesPromoted(call) || BindsCallOperands(call)
                || LendsConditionalReceiver(call) || (call.Method is null && UnknownUnions.Carrier(call.Type) is not null)
                || GenericReadonlyLoan.ReturnsLoan(call.Method) || RoutesExtensionReceiver(call)
                || (OptionalUnion.InnerType(receiver.Type) is { } present && ConvertedReceivers.Of(call.Method, present) is not null)
                || Unconsumed(call).Any(Evaluates)
                || (call.Method is { ClrReceiver.IsRef: false } && DynamicOperands.Spells(receiver.Type))
                || HiddenSlot.Closing(call) is not null);
    }

    internal static bool LendsConditionalReceiver(Expression use)
    {
        return ConditionalAccess(use) is { Receiver: var receiver }
            && ReceiverWrites.Uses(use).Select(run => run.Member).FirstOrDefault() is { } member
            && StructReceivers.Held(member) is var (declaring, level)
            && ConditionalPayload(receiver) is { } payload
            && OwnedTypes.IsValue(Requirement.Unrefined(Unaliased(payload)))
            && (member is Method extension && ExtensionCalls.Carrier(extension) is not null
                ? StructReceivers.ByLocation(extension)
                : ((declaring is StructType && level == ThisTier.Borrowed) || WritesStoredPayload(use, member, declaring, level, receiver, payload))
                    && (!AwaitsConditionalArguments(use) || ResumesConditionalReceiver(receiver)));
    }

    private static MemberAccessExpression? ConditionalAccess(Expression use)
    {
        return (use is InvocationExpression call ? call.Receiver : use) is MemberAccessExpression { IsConditional: true } access ? access : null;
    }

    private static bool WritesStoredPayload(Expression use, object member, MemberType? declaring, ThisTier level, Expression receiver, IMistType payload)
    {
        return declaring is StructType or AbstractType
            && PurityJudge.DefinitionOf(payload) is not MemberType { IsReadonly: true }
            && level is ThisTier.None or ThisTier.Borrowed && !StructReceivers.KeepsReceiver(member)
            && !NeedsWritableTemporary(Operands.Unwrapped(receiver))
            && (PlanLocation(receiver).MayHoldSource || ChainedOptionalField(receiver, AwaitsConditionalArguments(use)) is not null);
    }

    private static IMistType? ConditionalPayload(Expression receiver)
    {
        return OptionalUnion.InnerType(Unaliased(Requirement.Unrefined(TypeNameEmitter.Closed(receiver.Type))));
    }

    private static bool AwaitsConditionalArguments(Expression use)
    {
        return use is InvocationExpression call && !blockingAwaits && EmptySpread.InOrder(call.Arguments, call.EmptySpreads).Any(ContainsAwait);
    }

    private static bool ResumesConditionalReceiver(Expression receiver)
    {
        return (LenderStorage.Of(receiver) is { RequiresSelection: false, Place.Root: LocalVariable { IsRef: false } local }
                && receiver is not LocalReferenceExpression { IsNarrowed: true } && !HasSuspendedStorage(local))
            || ResumableLocationRoot(receiver) is not null
            || !PlanLocation(receiver).MayHoldSource;
    }

    internal static bool SequencesConditionalArguments(InvocationExpression call)
    {
        return LendsConditionalReceiver(call) && AwaitsConditionalArguments(call);
    }

    private static bool RoutesExtensionReceiver(InvocationExpression call)
    {
        return call.Method is { ClosedBlock: not null } method && ExtensionCalls.Carrier(method) is not null
            && !StructReceivers.ByLocation(method)
            && (DynamicOperands.Spells(((MemberAccessExpression)call.Receiver).Receiver.Type)
                || (CallTypeArguments(call) is var (_, parameters, _) && parameters.Any(SlotRoutes.IsValueRouted)));
    }

    internal static void EmitConditionalBranch(
        InvocationExpression call, CSharpWriter writer, DiagnosticBag diagnostics, string? lead = null, IMistType? slot = null)
    {
        if(AsyncStructReceiver.NeedsCell(QualifiedCall.Callee(call)) || AsyncStructReceiver.LosesWrites(call))
        {
            AsyncStructReceiver.RefuseConditional(call, writer, diagnostics);
            return;
        }

        var receiver = ((MemberAccessExpression)call.Receiver).Receiver;
        var lends = LendsConditionalReceiver(call);
        var resumes = SequencesConditionalArguments(call);
        var root = receiver;
        var readsLocation = lends;
        while(readsLocation && ChainedOptionalField(root, resumes) is { } field)
        {
            root = field.Receiver;
            readsLocation = HoldsValuePayload(root);
        }

        using var hoisted = EmitHoisted(UnitHoisting.Plan(root, location: readsLocation), writer, diagnostics);
        if(resumes && !ResumesConditionalReceiver(receiver))
        {
            RefuseConditionalReceiverAwait(call, diagnostics);
            return;
        }

        using var location = BindPresentCall(call, lends, diagnostics, out var present, out var test, resumes ? writer : null, out var resumed);
        writer.WriteLine($"if ({test})");
        using(writer.Block())
        {
            if(resumed is null)
            {
                emitPresent();
            }
            else
            {
                using var arguments = EmitHoisted(UnitHoisting.PlanConditionalArguments(present), writer, diagnostics);
                if(resumed.Value.Preparation is { } preparation)
                {
                    writer.WriteLine(preparation);
                }

                writer.WriteLine($"if ({resumed.Value.Test})");
                using(writer.Block())
                {
                    emitPresent();
                }

                EmitSkippedArgumentReleases(present, writer);
            }
        }

        void emitPresent()
        {
            if((lends || TaskResult.Dropped(call) is not null) && lead is null && LifetimeLowering.Active.EndsAtStatement(call))
            {
                var result = TemporaryName();
                EmitSequenced(present, $"{TypeNameEmitter.EmitInferable(call.Type)} {result} = ", writer, diagnostics);
                writer.WriteLine(DropInsertion.EndChain(result, call.Type, blocking: true, dropsResult: true, awaitsDrop: AwaitsValues));
            }
            else
            {
                EmitSequenced(present, lead, writer, diagnostics, slot: slot);
            }
        }
    }

    private static void EmitSkippedArgumentReleases(InvocationExpression call, CSharpWriter writer)
    {
        var parameters = call.Parameters;
        var releases = new List<(string Name, IMistType Type)>();
        for(var i = call.Arguments.Count - 1; i >= 0; i--)
        {
            var argument = call.Arguments[i];
            var slot = parameters is null ? -1 : ValuePack.SlotOf(parameters, call.Arguments.Count, i);
            var parameter = parameters is not null && slot >= 0 && slot < parameters.Count ? parameters[slot] : null;
            if(parameter?.Modifier is { IsRef: true } or { Ownership: OwnershipKind.Borrowed or OwnershipKind.Frozen }
                || !(LocalLifetimes.IsTracked(argument.Type) || (parameter?.Modifier.Ownership == OwnershipKind.Owned && LocalLifetimes.IsScoped(argument.Type)))
                || UnitHoisting.Substitution(argument) is not { } name)
            {
                continue;
            }

            releases.Add((name, argument.Type));
        }

        if(releases.Count == 0)
        {
            return;
        }

        writer.WriteLine("else");
        using(writer.Block())
        {
            foreach(var (name, type) in releases)
            {
                EmitRelease(name, type, writer);
            }
        }
    }

    private static void EmitConditionalValue(Expression use, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(use is InvocationExpression call && (AsyncStructReceiver.NeedsCell(QualifiedCall.Callee(call)) || AsyncStructReceiver.LosesWrites(call)))
        {
            AsyncStructReceiver.RefuseConditional(call, writer, diagnostics);
            return;
        }

        if(use is InvocationExpression sequenced && SequencesConditionalArguments(sequenced))
        {
            RefuseConditionalReceiverAwait(sequenced, diagnostics);
            writer.Append("default!");
            return;
        }

        using var location = BindPresentUse(use, LendsConditionalReceiver(use), diagnostics, out var present, out var test);
        writer.Append($"({test} ? ");
        EmitExpression(present, writer, diagnostics);
        writer.Append(" : ");
        EmitAbsentCall(use, writer, diagnostics);
        writer.Append(")");
    }

    private static BoundCallScope? BindPresentUse(Expression use, bool lends, DiagnosticBag diagnostics, out Expression present, out string test)
    {
        if(use is InvocationExpression call)
        {
            var bound = BindPresentCall(call, lends, diagnostics, out var invocation, out test, resume: null, out _);
            present = invocation;
            return bound;
        }

        var scope = BindPresent((MemberAccessExpression)use, OptionalUnion.InnerType(use.Type) ?? use.Type, lends, diagnostics, out var read, out test, resume: null, out _);
        present = read;
        return scope;
    }

    private static void EmitAbsentCall(Expression call, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(UnknownUnions.Carrier(call.Type)?.Constituents.FirstOrDefault(OptionalUnion.IsVoid) is { } absent)
        {
            writer.Append($"({TypeNameEmitter.Emit(call.Type)})");
            EmitEntering(new VoidLiteralExpression(call.Node, VoidReading.Singleton, absent), call.Type, writer, diagnostics);
            return;
        }

        writer.Append($"default({TypeNameEmitter.Emit(call.Type)})");
    }

    private static void EmitLiftedCarrier(Expression value, int precedence, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(!EmitNullableCarrierEntry(value, value.Type, writer, diagnostics))
        {
            EmitSubExpression(value, precedence, writer, diagnostics);
        }
    }

    internal static string RenderAbsentCall(InvocationExpression call, DiagnosticBag diagnostics)
    {
        var writer = new CSharpWriter();
        EmitAbsentCall(call, writer, diagnostics);
        return writer.ToString();
    }

    private static BoundCallScope? BindPresentCall(
        InvocationExpression call, bool lends, DiagnosticBag diagnostics, out InvocationExpression invocation, out string test,
        CSharpWriter? resume, out (string Test, string? Preparation)? resumed)
    {
        var access = (MemberAccessExpression)call.Receiver;
        var bound = BindPresent(access, access.Type, lends, diagnostics, out var target, out test, resume, out resumed);
        invocation = new InvocationExpression(call.Node, target, call.Arguments,
            OptionalUnion.InnerType(call.Type) ?? call.Type, call.Method, call.ParameterTypes)
        {
            ReceiverPath = call.ReceiverPath,
            Captures = call.Captures,
            CatchAdapter = call.CatchAdapter,
            DefaultClosing = call.DefaultClosing,
            ContextTypes = call.ContextTypes,
            InAsyncContext = call.InAsyncContext,
            InvokeMethod = call.InvokeMethod,
            IsImplicit = call.IsImplicit,
            WrittenRef = call.WrittenRef,
            EmptySpreads = call.EmptySpreads,
        };
        return bound;
    }

    private static BoundCallScope? BindPresent(
        MemberAccessExpression access, IMistType type, bool lends, DiagnosticBag diagnostics, out MemberAccessExpression target, out string test,
        CSharpWriter? resume, out (string Test, string? Preparation)? resumed)
    {
        var name = TemporaryName();
        var tag = TaggedOptional.VoidArm(access.Receiver.Type);
        var payload = lends ? OptionalUnion.InnerType(Unaliased(Requirement.Unrefined(access.Receiver.Type))) as TypeParameter ?? ConditionalPayload(access.Receiver)
            : tag is not null ? access.BoundReceiverType : OptionalUnion.InnerType(access.Receiver.Type);
        var local = new LocalVariable(name, payload ?? access.Receiver.Type);
        var receiver = new LocalReferenceExpression(access.Receiver.Node, local);
        target = new MemberAccessExpression(access.Node, receiver, access.MemberName, type,
            access.TypeArguments, member: access.Member)
        {
            BoundReceiverType = access.BoundReceiverType,
            Captures = access.Captures,
        };
        resumed = null;
        if(!lends)
        {
            var subject = RenderAt(access.Receiver, RelationalPrecedence, diagnostics);
            test = tag is null ? $"{subject} is {{ }} {name}" : $"{subject} is {{ Is{tag}: false }} {name}";
            return tag is null ? null : new BoundCallScope(new() { [receiver] = $"{name}.WithoutVoid()" });
        }

        LifetimeLowering.RequireRuntime();
        string slot;
        string? holderTest = null;
        string? resumedHolderTest = null;
        if(ChainedOptionalField(access.Receiver, resume is not null) is { } field)
        {
            (slot, holderTest, resumedHolderTest) = BindChainedField(field, resume, diagnostics);
        }
        else
        {
            slot = resume is null
                ? RenderBoundLocation(access.Receiver, readOnly: false, diagnostics)
                : ResumableOptionalSlot(access.Receiver, resume, diagnostics);
        }

        var payloadRead = PresentPayload(slot);
        var presentTest = $"{payloadRead} is {{ IsEmpty: false }} {name}";
        test = holderTest + presentTest;
        if(resume is not null)
        {
            test = $"{holderTest}{slot} is not null";
            // C# treats the span pattern on a nested payload as live across the earlier await.
            resumed = resumedHolderTest is null ? (presentTest, null)
                : ($"!{name}.IsEmpty", $"var {name} = {resumedHolderTest} ? {payloadRead} : default;");
        }

        return new BoundCallScope(new() { [receiver] = $"{name}[0]" });
    }

    private static MemberAccessExpression? ChainedOptionalField(Expression receiver, bool resumes)
    {
        return UnitHoisting.Substitution(receiver) is null
            && Operands.Unwrapped(receiver) is MemberAccessExpression
            {
                IsConditional: true, Member: FieldResult { Field.Modifiers.IsStatic: false } lookup, Receiver: var owner,
            } access
            && ConditionalPayload(owner) is { } holder
            && (TypeNameEmitter.IsReferenceKind(holder)
                || (HoldsValuePayload(owner) && (ChainedOptionalField(owner, resumes) is not null
                    || (IsDirectLocation(owner) && !NeedsWritableTemporary(owner) && (!resumes || ResumesConditionalReceiver(owner))))))
            && OptionalUnion.IsOptional(Requirement.Unrefined(TypeNameEmitter.Closed(
                TypeSubstitution.ForMember(holder as ConstructedType, lookup, interner: null).Apply(lookup.Field.Type, interner: null))))
            && WritableField(lookup.Field, access, owner)
            ? access : null;
    }

    private static (string Slot, string InitialGuard, string? ResumedGuard) BindChainedField(
        MemberAccessExpression field, CSharpWriter? resume, DiagnosticBag diagnostics)
    {
        var owner = field.Receiver;
        if(!HoldsValuePayload(owner))
        {
            var holder = TemporaryName();
            return (RenderChainedField(field, holder, diagnostics),
                $"{RenderAt(owner, RelationalPrecedence, diagnostics)} is {{ }} {holder} && ", null);
        }

        string slot;
        string? initialGuard = null;
        string? resumedGuard = null;
        if(ChainedOptionalField(owner, resume is not null) is { } parent)
        {
            (slot, initialGuard, resumedGuard) = BindChainedField(parent, resume, diagnostics);
        }
        else
        {
            slot = resume is null
                ? RenderBoundLocation(owner, readOnly: false, diagnostics)
                : ResumableOptionalSlot(owner, resume, diagnostics);
        }

        var payload = PresentPayload(slot);
        if(resume is null)
        {
            var holder = TemporaryName();
            return (RenderChainedField(field, $"{holder}[0]", diagnostics),
                $"{initialGuard}{payload} is {{ IsEmpty: false }} {holder} && ", null);
        }

        var guard = $"{slot} is not null";
        return (RenderChainedField(field, $"{payload}[0]", diagnostics), $"{initialGuard}{guard} && ",
            resumedGuard is null ? guard : $"{resumedGuard} && {guard}");
    }

    private static string PresentPayload(string slot)
    {
        return $"{TypeNames.Of("MistOwnership")}.PresentPayload(ref {slot})";
    }

    private static string RenderChainedField(MemberAccessExpression field, string holder, DiagnosticBag diagnostics)
    {
        var local = new LocalReferenceExpression(field.Receiver.Node, new LocalVariable(holder, ConditionalPayload(field.Receiver)!));
        var access = new MemberAccessExpression(field.Node, local, field.MemberName, field.Type, field.TypeArguments, member: field.Member)
        {
            BoundReceiverType = field.BoundReceiverType,
            Captures = field.Captures,
        };
        using var binding = new BoundCallScope(new() { [local] = holder });
        return RenderBoundLocation(access, readOnly: false, diagnostics);
    }

    private static string ResumableOptionalSlot(Expression receiver, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(ResumableLocationRoot(receiver) is { } root)
        {
            return BindResumableLocation(receiver, root, readOnly: false, writer, diagnostics);
        }

        if(PlanLocation(receiver).MayHoldSource)
        {
            return RenderBoundLocation(receiver, readOnly: false, diagnostics);
        }

        if(LifetimeLowering.LentAt(receiver) is { } held)
        {
            writer.WriteLine($"_ = {Render(receiver, diagnostics)};");
            return held.Temp;
        }

        var name = TemporaryName();
        writer.WriteLine($"{TypeNameEmitter.EmitInferable(receiver.Type)} {name} = {Render(receiver, diagnostics)};");
        return name;
    }

    private static void RefuseConditionalReceiverAwait(InvocationExpression call, DiagnosticBag diagnostics)
    {
        diagnostics.ReportAtNodeTyped(BackendDiagnostics.LentLocationInAsync, call.Node, null, new NameValue(call.Method!.Name),
            new EnumValue("the conditional receiver selects its payload before an argument awaits"));
    }
}