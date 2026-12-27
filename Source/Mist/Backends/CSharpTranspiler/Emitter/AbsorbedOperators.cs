using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The operator slots of a CLR interface that no C# operator of the type itself fills, each implemented explicitly with a
/// call. A derived struct lists the interface for an ancestor, whose operator it cannot declare again, since a C#
/// operator must take its declaring type. A type's own operator can be emitted as a method
/// (<see cref="OperatorMethods"/>), which fills no operator slot, and any type can declare one.
/// </summary>
internal static class AbsorbedOperators
{
    public static void EmitAnswers(ConcreteType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        var absorbs = type is StructType { BaseType: not null };
        if(!absorbs && !type.OperatorsList.Concat<Method>(type.CastOperatorsList).Any(OperatorMethods.Applies))
        {
            return;
        }

        var chain = ConformanceAnalyzer.ReceiverChain(type).ToList();
        var interner = AsyncPromotion.Interner ?? new();
        var answered = new HashSet<string>(StringComparer.Ordinal);

        foreach(var (closing, definition, substitution) in AbstractInheritance.Reached(SlotLift.Reached(type), interner: null).DistinctBy(each => each.Type.FullyQualifiedName, StringComparer.Ordinal))
        {
            foreach(var slot in definition.OperatorsList.Concat<Method>(definition.CastOperatorsList).Where(slot => slot.IsClrStaticInterfaceSlot))
            {
                var (answer, owner, inheritance) = ContextAnalyzer.StaticAnswer(EmissionFlow.Graphs.Clones, slot, substitution, chain, interner);
                if(answer is null || !(ReferenceEquals(owner, type) ? OperatorMethods.Applies(answer) : absorbs))
                {
                    continue;
                }

                var interfaceName = TypeNameEmitter.Emit(SlotLift.Base(closing, type) ?? closing);
                using var closed = TypeNameEmitter.Substituting(inheritance);
                using var reach = OperatorMethods.Applies(answer) ? SlotReach.OfOperator(answer) : null;
                var result = TypeNameEmitter.Emit(answer.ReturnType);
                var operands = answer.ParametersList.Select(parameter => IdentifierSpelling.Of(parameter.Name)).ToList();
                var (header, applied) = answer switch
                {
                    CastOperator cast => ($"{(cast.IsImplicit ? "implicit" : "explicit")} {interfaceName}.operator {result}", $"({result}){operands[0]}"),
                    Operator { IsUnary: true } unary => ($"{result} {interfaceName}.operator {unary.Symbol}", $"{unary.Symbol}{operands[0]}"),
                    _ => ($"{result} {interfaceName}.operator {((Operator)answer).Symbol}", $"{operands[0]} {((Operator)answer).Symbol} {operands[1]}"),
                };

                var value = OperatorMethods.Applies(answer)
                    ? OperatorMethods.Call(answer, OperatorMethods.Owner(answer, converted: null, inheritance), operands, diagnostics) : applied;

                if(!answered.Add($"{header}({string.Join(",", answer.ParametersList.Select(OverloadNames.ParameterKey))})"))
                {
                    continue;
                }

                TypeEmitter.SeparateMember(writer, ref anyEmitted);
                writer.WriteLine($"static {header}({ParameterEmitter.Emit(answer.ParametersList, diagnostics)}) => {value};");
            }
        }
    }
}