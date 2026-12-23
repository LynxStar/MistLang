using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The operator slots of a CLR interface that a derived struct lists for an ancestor. The ancestor's operator cannot be
/// declared again on the struct, since a C# operator must take its declaring type, so the slot is implemented explicitly
/// and calls the ancestor's.
/// </summary>
internal static class AbsorbedOperators
{
    public static void EmitAnswers(StructType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        var chain = ConformanceAnalyzer.ReceiverChain(type).ToList();
        var interner = AsyncPromotion.Interner ?? new();

        foreach(var (closing, definition, substitution) in AbstractInheritance.Reached(SlotLift.Reached(type), interner: null).DistinctBy(each => each.Type.FullyQualifiedName, StringComparer.Ordinal))
        {
            foreach(var slot in definition.OperatorsList.Concat<Method>(definition.CastOperatorsList).Where(slot => slot.IsClrStaticInterfaceSlot))
            {
                var (answer, owner, inheritance) = ContextAnalyzer.StaticAnswer(slot, substitution, chain, interner);
                if(answer is null || ReferenceEquals(owner, type))
                {
                    continue;
                }

                var interfaceName = TypeNameEmitter.Emit(SlotLift.Base(closing, type) ?? closing);
                using var closed = TypeNameEmitter.Substituting(inheritance);
                var result = TypeNameEmitter.Emit(answer.ReturnType);
                var operands = answer.ParametersList.Select(parameter => IdentifierSpelling.Of(parameter.Name)).ToList();
                var (header, value) = answer switch
                {
                    CastOperator cast => ($"{(cast.IsImplicit ? "implicit" : "explicit")} {interfaceName}.operator {result}", $"({result}){operands[0]}"),
                    Operator { IsUnary: true } unary => ($"{result} {interfaceName}.operator {unary.Symbol}", $"{unary.Symbol}{operands[0]}"),
                    _ => ($"{result} {interfaceName}.operator {((Operator)answer).Symbol}", $"{operands[0]} {((Operator)answer).Symbol} {operands[1]}"),
                };

                TypeEmitter.SeparateMember(writer, ref anyEmitted);
                writer.WriteLine($"static {header}({ParameterEmitter.Emit(answer.ParametersList, diagnostics)}) => {value};");
            }
        }
    }
}