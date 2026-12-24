using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class AsyncSlotReceiver
{
    private const string Receiver = "ǀReceiver";
    private const string Cell = "ǀcell";
    private const string Box = "ǀbox";

    public static Method? Slot(Method? method)
    {
        var slot = method?.SourceDeclaration ?? method;
        return slot is { Modifiers: { IsAsync: true, IsStatic: false }, DeclaringType: AbstractType { Assembly.HasMistSource: true } owner }
            && TypeEmitter.ProducesDeclaration(owner) && !AbstractDispatch.Dispatched(slot)
            && !UnionSpecialization.Specializes(owner) && !UnionSpecialization.Specializes(slot)
            && !owner.TypeParametersList.Exists(parameter => parameter.IsPack)
            && !slot.TypeParametersList.Exists(parameter => parameter.IsPack)
            ? slot : null;
    }

    public static bool RunsWritingAnswer(InvocationExpression call)
    {
        return call is { DefaultClosing: null, Receiver: MemberAccessExpression { IsConditional: false } access }
            && Requirement.Unrefined(TypeNameEmitter.Closed(access.Receiver.Type)) is TypeParameter
            && Slot(call.Method) is { } slot && (AsyncReceiverSignatures.IsWritingDefault(slot) || SlotWriters.Contains(slot));
    }

    public static string Name(Method slot)
    {
        return Name(slot, "ǀAsyncReceiverǀ");
    }

    public static string BoxedName(Method slot)
    {
        return Name(slot, "ǀAsyncBoxedǀ");
    }

    private static string BoxName(Method slot)
    {
        return Name(slot, "ǀAsyncBoxǀ");
    }

    private static string Name(Method slot, string prefix)
    {
        return $"{prefix}{OverloadNames.Encoded(slot.DeclaringType!.FullyQualifiedName)}ǀ{OverloadNames.Spelled(slot).TrimStart('@')}";
    }

    public static string WithReceiver(string receiver, string arguments)
    {
        return arguments.Length == 0 ? $"<{receiver}>" : $"<{receiver}, {arguments[1..]}";
    }

    public static void EmitContract(Method slot, AbstractType owner, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        // A lifted type slot can be a parameter of both the abstract and the generated method.
        var receiverConstraint = TypeEmitter.EmitTypeName(owner);
        using var names = RenameMethodParameters(slot);
        var signature = Signature(slot, Name(slot), diagnostics);
        var constraints = MethodEmitter.ConstraintLines(slot);
        constraints.Insert(0, $"where {Receiver} : {receiverConstraint}");
        TypeEmitter.WriteHeader($"static virtual {signature}", constraints, writer);
        var types = MethodEmitter.ForwardingTypeArguments(slot);
        var arguments = MethodEmitter.ForwardingArguments(slot);
        var call = $"{Cell}.Value!.{OverloadNames.Spelled(slot)}{types}({arguments})";
        if(!SlotWriters.IsBoxed(slot))
        {
            writer.WriteLine($"    => {call};");
            return;
        }

        writer.WriteLine($"    => typeof({Receiver}).IsValueType ? {call} : {Cell}.Value!.{BoxedName(slot)}{types}({arguments});");
        writer.WriteBlankLine();
        TypeEmitter.WriteHeader(MethodEmitter.EmitSignature(slot, diagnostics, BoxedName(slot)), MethodEmitter.ConstraintLines(slot), writer);
        writer.WriteLine($"    => {BoxName(slot)}{types}(this{(arguments.Length == 0 ? "" : ", ")}{arguments});");
        writer.WriteBlankLine();
        TypeEmitter.WriteHeader(MethodEmitter.EmitSignature(slot, diagnostics, BoxName(slot), leadingParameter: $"object {Box}"), MethodEmitter.ConstraintLines(slot), writer);
        writer.WriteLine($"    => {OverloadNames.Spelled(slot)}{types}({arguments});");
    }

    public static IEnumerable<SlotWriters.Answer> Answers(StructType owner)
    {
        var reached = owner.IsRef ? [] : QualifiedAnswers.Reached(owner).Where(each => each.Abstract.MethodsList.Exists(method => Slot(method) is not null)
            && InheritedAbstracts.Holds(owner, each.Closing)).ToList();
        if(reached.Count == 0)
        {
            yield break;
        }

        var fillers = ConformanceAnalyzer.Fillers(owner).ToList();
        var defaults = CellDefaults.For(owner);
        foreach(var (closing, definition, substitution, conformance) in reached)
        {
            foreach(var slot in definition.MethodsList.Where(method => Slot(method) is not null))
            {
                var answer = ConformanceAnswers.Method(slot, substitution, fillers, conformance, AsyncPromotion.Interner, closing: closing, conformer: owner);
                var runsDefault = answer?.Member is null or { DeclaringType: AbstractType };
                var restated = runsDefault ? defaults.Find(entry => ReferenceEquals(entry.Method, slot) && ContextKeys.Same(entry.Closing, closing)) : null;
                var stored = runsDefault && restated is null ? StoredDefaults.Restated(slot, owner, closing) : null;
                if((restated?.Method ?? stored?.Member ?? answer?.Member) is { } source && (restated is not null || AsyncStructReceiver.AcceptsStorage(source)))
                {
                    yield return new SlotWriters.Answer(owner, closing, substitution, slot, source, restated?.GeneratedName ?? stored?.Name ?? QualifiedCall.OwnName(source),
                        restated is null && stored is null ? answer!.Target : null, restated);
                }
            }
        }
    }

    public static void EmitAnswers(StructType owner, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        var written = new HashSet<string>(StringComparer.Ordinal);
        var receiver = TypeNameEmitter.Emit(RespelledGroups.OpenOwner(owner));
        foreach(var answer in Answers(owner))
        {
            var (slot, source) = (answer.Slot, answer.Member);
            var interfaceName = TypeNameEmitter.Emit(SlotLift.Base(answer.Closing, owner) ?? answer.Closing);
            using var closed = TypeNameEmitter.Substituting(answer.Substitution);
            using var names = RenameMethodParameters(slot);
            var signature = Signature(slot, $"{interfaceName}.{Name(slot)}", diagnostics);
            if(!written.Add(signature))
            {
                continue;
            }

            var types = MethodEmitter.ForwardingTypeArguments(slot, source);
            var arguments = MethodEmitter.ForwardingArguments(slot, source, answer.Target);
            var tail = arguments.Length == 0 ? "" : ", " + arguments;
            TypeEmitter.SeparateMember(writer, ref anyEmitted);
            // Constrained dispatch selects this implementation through the same type that closes the caller's cell.
            var awaits = SlotBridgeEmitter.AwaitsAnswer(slot);
            TypeEmitter.WriteHeader($"static {(awaits ? "async " : "")}{signature}", MethodEmitter.ConstraintLines(slot, overriding: true), writer);
            var loanType = AsyncLoanRuntime.PlainType(receiver);
            var loan = $"(({loanType})(object){Cell})";
            var declaration = AsyncPromotion.Declaration(source);
            var takesLoan = BodyEmitter.UsesAsyncReceiverLoan(owner) || AsyncReceiverSignatures.TakesLoan(declaration);
            var storage = takesLoan ? loan
                : AsyncReceiverSignatures.RefusesLoan(declaration) ? $"({loan}.NativeCell ?? new {AsyncLentLocations.CellType(receiver)}({loan}.Value))"
                : $"{loan}.NativeCell";
            writeCall(storage);
            if(takesLoan && answer.Restated is null && SlotWriters.IsBoxed(slot))
            {
                writer.WriteBlankLine();
                TypeEmitter.WriteHeader((awaits ? "async " : "") + MethodEmitter.EmitSignature(slot, diagnostics, $"{interfaceName}.{BoxName(slot)}", leadingParameter: $"object {Box}"),
                    MethodEmitter.ConstraintLines(slot, overriding: true), writer);
                writeCall($"new {loanType}(() => ref {TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.Unbox<{receiver}>({Box}))");
            }

            void writeCall(string storage)
            {
                writer.WriteLine($"    => {(awaits ? "await " : "")}{receiver}.{answer.Name}{types}({storage}{tail});");
            }
        }
    }

    private static IDisposable? RenameMethodParameters(Method slot)
    {
        var declared = slot.TypeParametersList;
        if(declared.Count == 0)
        {
            return null;
        }

        var names = new Dictionary<TypeParameter, string>();
        foreach(var parameter in declared.Concat(SlotLift.Synthesized(declared)))
        {
            names.Add(parameter, $"ǀMethodType{names.Count}");
        }

        return DependentCarrierNames.RenamingParameters(names);
    }

    private static string Signature(Method slot, string name, DiagnosticBag diagnostics)
    {
        return MethodEmitter.EmitSignature(slot, diagnostics, name,
            leadingParameter: $"{AsyncLoanRuntime.PlainType(Receiver)} {Cell}", leadingTypeParameter: Receiver);
    }
}