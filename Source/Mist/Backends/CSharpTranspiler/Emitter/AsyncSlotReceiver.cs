using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class AsyncSlotReceiver
{
    private const string Receiver = "ǀReceiver";
    private const string Cell = "ǀcell";
    private const string Loan = "ǀloan";
    private const string Held = "ǀheld";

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

    public static bool RunsWritingDefault(InvocationExpression call)
    {
        return call is { DefaultClosing: null, Receiver: MemberAccessExpression { IsConditional: false } access }
            && Requirement.Unrefined(TypeNameEmitter.Closed(access.Receiver.Type)) is TypeParameter
            && Slot(call.Method) is { } slot && AsyncReceiverSignatures.IsWritingDefault(slot);
    }

    public static string Name(Method slot)
    {
        return $"ǀAsyncReceiverǀ{OverloadNames.Encoded(slot.DeclaringType!.FullyQualifiedName)}ǀ{OverloadNames.Spelled(slot).TrimStart('@')}";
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
        var member = OverloadNames.Spelled(slot) + MethodEmitter.ForwardingTypeArguments(slot);
        writer.WriteLine($"    => {Cell}.Value!.{member}({MethodEmitter.ForwardingArguments(slot)});");
    }

    public static void EmitAnswers(StructType owner, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        if(owner.IsRef)
        {
            return;
        }

        var fillers = ConformanceAnalyzer.Fillers(owner).ToList();
        var written = new HashSet<string>(StringComparer.Ordinal);
        var receiver = TypeNameEmitter.Emit(RespelledGroups.OpenOwner(owner));
        foreach(var (closing, definition, substitution, conformance) in QualifiedAnswers.Reached(owner).Where(each => InheritedAbstracts.Holds(owner, each.Closing)))
        {
            var interfaceName = TypeNameEmitter.Emit(SlotLift.Base(closing, owner) ?? closing);
            foreach(var slot in definition.MethodsList)
            {
                if(Slot(slot) is null)
                {
                    continue;
                }

                var answer = ConformanceAnswers.Method(slot, substitution, fillers, conformance, AsyncPromotion.Interner, closing: closing, conformer: owner);
                var runsDefault = answer is null or { Member.DeclaringType: AbstractType } && AsyncStructReceiver.RequiresLocation(slot, owner);
                if(!runsDefault && !AsyncStructReceiver.AcceptsStorage(answer?.Member))
                {
                    continue;
                }

                using var closed = TypeNameEmitter.Substituting(substitution);
                using var names = RenameMethodParameters(slot);
                var signature = Signature(slot, $"{interfaceName}.{Name(slot)}", diagnostics);
                if(!written.Add(signature))
                {
                    continue;
                }

                if(runsDefault)
                {
                    TypeEmitter.SeparateMember(writer, ref anyEmitted);
                    EmitDefaultAnswer(slot, signature, interfaceName, receiver, writer);
                    continue;
                }

                var source = answer!.Member;
                var name = source.ImplementedClosing is null ? OverloadNames.Spelled(source) : QualifiedCall.HiddenName(source);
                var types = MethodEmitter.ForwardingTypeArguments(slot, source);
                var arguments = MethodEmitter.ForwardingArguments(slot, source, answer.Target);
                var tail = arguments.Length == 0 ? "" : ", " + arguments;
                TypeEmitter.SeparateMember(writer, ref anyEmitted);
                // Constrained dispatch selects this implementation through the same type that closes the caller's cell.
                var awaits = SlotBridgeEmitter.AwaitsAnswer(slot);
                TypeEmitter.WriteHeader($"static {(awaits ? "async " : "")}{signature}", MethodEmitter.ConstraintLines(slot, overriding: true), writer);
                var loanType = AsyncLoanRuntime.PlainType(receiver);
                var loan = $"(({loanType})(object){Cell})";
                var storage = BodyEmitter.UsesAsyncReceiverLoan(owner) || AsyncReceiverSignatures.TakesLoan(AsyncPromotion.Declaration(source)) ? loan : $"{loan}.NativeCell";
                writer.WriteLine($"    => {(awaits ? "await " : "")}{receiver}.{name}{types}({storage}{tail});");
            }
        }
    }

    /// <summary>
    /// A default's body stays on the interface, so through a type parameter C# runs it on a box. The box outlives the
    /// body's awaits and then hands the caller's cell what the body left in it, however the body ends.
    /// </summary>
    private static void EmitDefaultAnswer(Method slot, string signature, string interfaceName, string receiver, CSharpWriter writer)
    {
        var call = $"await {Held}.{OverloadNames.Spelled(slot)}{MethodEmitter.ForwardingTypeArguments(slot)}({MethodEmitter.ForwardingArguments(slot)});";
        TypeEmitter.WriteHeader($"static async {signature}", MethodEmitter.ConstraintLines(slot, overriding: true), writer);
        using(writer.Block())
        {
            writer.WriteLine($"var {Loan} = ({AsyncLoanRuntime.PlainType(receiver)})(object){Cell};");
            writer.WriteLine($"{interfaceName} {Held} = {Loan}.Value;");
            writer.WriteLine("try");
            using(writer.Block())
            {
                writer.WriteLine(OptionalUnion.IsVoid(TaskResult.Of(slot.ReturnType) ?? slot.ReturnType) ? call : $"return {call}");
            }

            writer.WriteLine("finally");
            using(writer.Block())
            {
                writer.WriteLine($"{Loan}.Value = ({receiver}){Held};");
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