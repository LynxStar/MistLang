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
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static bool NeedsConditionalBranch(InvocationExpression call)
    {
        return call.Receiver is MemberAccessExpression { IsConditional: true }
            && (CompletesPromoted(call) || BindsCallOperands(call)
                || LendsConditionalReceiver(call)
                || RoutesExtensionReceiver(call)
                || Unconsumed(call).Any(Evaluates));
    }

    internal static bool LendsConditionalReceiver(InvocationExpression call)
    {
        return call is { Receiver: MemberAccessExpression { IsConditional: true, Receiver: var receiver }, Method: { Modifiers.IsStatic: false } method }
            && ConditionalPayload(receiver) is { } payload
            && OwnedTypes.IsValue(Requirement.Unrefined(Unaliased(payload)))
            && (ExtensionCalls.Carrier(method) is not null
                ? StructReceivers.ByLocation(method)
                : (method.SourceDeclaration ?? method).DeclaringType is StructType && StructReceivers.Level(method) == ThisTier.Borrowed
                    && (!AwaitsConditionalArguments(call) || ResumesConditionalReceiver(receiver)));
    }

    private static IMistType? ConditionalPayload(Expression receiver)
    {
        return OptionalUnion.InnerType(Unaliased(Requirement.Unrefined(TypeNameEmitter.Closed(receiver.Type))));
    }

    private static bool AwaitsConditionalArguments(InvocationExpression call)
    {
        return !blockingAwaits && call.Arguments.Any(ContainsAwait);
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
            && CallTypeArguments(call) is var (_, parameters, _) && parameters.Any(SlotRoutes.IsValueRouted);
    }

    internal static void EmitConditionalBranch(
        InvocationExpression call, CSharpWriter writer, DiagnosticBag diagnostics, string? lead = null, IMistType? slot = null)
    {
        if(AsyncStructReceiver.NeedsCell(call.Method))
        {
            AsyncStructReceiver.RefuseConditional(call, writer, diagnostics);
            return;
        }

        var receiver = ((MemberAccessExpression)call.Receiver).Receiver;
        var lends = LendsConditionalReceiver(call);
        using var hoisted = EmitHoisted(UnitHoisting.Plan(receiver, location: lends), writer, diagnostics);
        var resumes = SequencesConditionalArguments(call);
        if(resumes && !ResumesConditionalReceiver(receiver))
        {
            RefuseConditionalReceiverAwait(call, diagnostics);
            return;
        }

        using var location = BindPresentCall(call, lends, diagnostics, out var present, out var test, resumes ? writer : null, out var resumedTest);
        writer.WriteLine($"if ({test})");
        using(writer.Block())
        {
            if(resumedTest is null)
            {
                emitPresent();
            }
            else
            {
                using var arguments = EmitHoisted(UnitHoisting.PlanConditionalArguments(present), writer, diagnostics);
                writer.WriteLine($"if ({resumedTest})");
                using(writer.Block())
                {
                    emitPresent();
                }

                EmitSkippedArgumentReleases(present, writer);
            }
        }

        void emitPresent()
        {
            if(lends && lead is null && LifetimeLowering.Active.EndsAtStatement(call))
            {
                var result = TemporaryName();
                EmitSequenced(present, $"{TypeNameEmitter.EmitInferable(call.Type)} {result} = ", writer, diagnostics);
                writer.WriteLine(DropInsertion.EndChain(result, call.Type, blocking: true));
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

    private static void EmitConditionalValue(InvocationExpression call, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(AsyncStructReceiver.NeedsCell(call.Method))
        {
            AsyncStructReceiver.RefuseConditional(call, writer, diagnostics);
            return;
        }

        if(SequencesConditionalArguments(call))
        {
            RefuseConditionalReceiverAwait(call, diagnostics);
            writer.Append("default!");
            return;
        }

        using var location = BindPresentCall(call, LendsConditionalReceiver(call), diagnostics, out var present, out var test, resume: null, out _);
        writer.Append($"({test} ? ");
        EmitExpression(present, writer, diagnostics);
        writer.Append($" : default({TypeNameEmitter.Emit(call.Type)}))");
    }

    private static BoundCallScope? BindPresentCall(
        InvocationExpression call, bool lends, DiagnosticBag diagnostics, out InvocationExpression invocation, out string test,
        CSharpWriter? resume, out string? resumedTest)
    {
        var access = (MemberAccessExpression)call.Receiver;
        var name = TemporaryName();
        var payload = lends ? ConditionalPayload(access.Receiver) : OptionalUnion.InnerType(access.Receiver.Type);
        var local = new LocalVariable(name, payload ?? access.Receiver.Type);
        var receiver = new LocalReferenceExpression(access.Receiver.Node, local);
        var target = new MemberAccessExpression(access.Node, receiver, access.MemberName, access.Type,
            access.TypeArguments, member: access.Member)
        {
            BoundReceiverType = access.BoundReceiverType,
            Captures = access.Captures,
        };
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
        };
        resumedTest = null;
        if(!lends)
        {
            test = $"{RenderAt(access.Receiver, RelationalPrecedence, diagnostics)} is {{ }} {name}";
            return null;
        }

        LifetimeLowering.RequireRuntime();
        var slot = resume is null
            ? RenderBoundLocation(access.Receiver, readOnly: false, diagnostics)
            : ResumableOptionalSlot(access.Receiver, resume, diagnostics);
        var presentTest = $"{TypeNames.Of("MistOwnership")}.PresentPayload(ref {slot}) is {{ IsEmpty: false }} {name}";
        test = presentTest;
        if(resume is not null)
        {
            test = $"{slot} is not null";
            resumedTest = presentTest;
        }

        return new BoundCallScope(new() { [receiver] = $"{name}[0]" });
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