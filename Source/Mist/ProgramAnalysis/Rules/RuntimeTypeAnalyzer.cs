using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class RuntimeTypeAnalyzer : IProgramAnalyzer
{
    public string Id => "runtime-type-evidence";

    public void Analyze(AnalysisContext context)
    {
        var parameters = new Lazy<HashSet<TypeParameter>>(() => CapturedParameters(context.Model.ConstructorConstraintClosures));
        foreach(var node in context.Nodes)
        {
            switch(node)
            {
                case TypeLiteralExpression literal when CapturedSlot(literal.ReferencedType, parameters) is { } slot:
                    context.Report(BackendDiagnostics.TypeValueOfValueRoutedClosing, literal.Node, [literal],
                        DiagnosticSnapshot.Type(literal.ReferencedType), new NameValue(slot.Name));
                    break;

                case TypeTestPattern { IsFailed: false } test when UncheckedSequence(test.NarrowedType) is { } sequence:
                    context.Report(BackendDiagnostics.UnsupportedSizedElementTest, test.Node, [], DiagnosticSnapshot.Type(sequence));
                    break;
            }
        }
    }

    internal static HashSet<TypeParameter> CapturedParameters(ScopedConstraintClosures closings)
    {
        var captured = closings.Closings.Where(use => use.Argument is CapturedValue).Select(use => use.Parameter).ToHashSet();
        var forwarded = closings.OpenClosings.ToLookup(use => use.Argument, use => use.Parameter);
        var pending = new Queue<TypeParameter>(captured);
        while(pending.TryDequeue(out var current))
        {
            foreach(var target in forwarded[current])
            {
                if(captured.Add(target))
                {
                    pending.Enqueue(target);
                }
            }
        }

        return captured;
    }

    internal static TypeParameter? CapturedSlot(IMistType type, Lazy<HashSet<TypeParameter>> parameters)
    {
        for(var closing = Requirement.Unrefined(type) as ConstructedType; closing is not null; closing = closing.Enclosing)
        {
            if(closing.Definition is not IHasTypeParameters generic || WellKnownTypes.HasErasedLength(closing.Definition))
            {
                continue;
            }

            foreach(var (slot, argument) in generic.TypeParametersList.Zip(closing.TypeArguments))
            {
                if(slot is { IsDependent: true, IsPack: false }
                    && (argument is CapturedValue || (argument is TypeParameter parameter && parameters.Value.Contains(parameter))))
                {
                    return slot;
                }
            }
        }

        return null;
    }

    internal static IMistType? UncheckedSequence(IMistType tested)
    {
        return Requirement.Unrefined(tested) switch
        {
            ConstructedType { TypeArguments: [var element, _] } sequence when WellKnownTypes.HasErasedLength(sequence.Definition)
                => RequiresLength(element) ? sequence : UncheckedSequence(element),
            ITupleType tuple => tuple.ElementTypes.Select(UncheckedSequence).FirstOrDefault(found => found is not null),
            UnionType union when OptionalUnion.InnerType(union) is { } inner => UncheckedSequence(inner),
            _ => null,
        };
    }

    private static bool RequiresLength(IMistType type)
    {
        return Requirement.Unrefined(type) switch
        {
            ConstructedType { TypeArguments: [_, LiftedType or CapturedValue or RefinementArgument or TypeParameter { IsDependent: true }] } sequence
                => WellKnownTypes.HasErasedLength(sequence.Definition),
            ITupleType tuple => tuple.ElementTypes.Any(RequiresLength),
            UnionType union when OptionalUnion.InnerType(union) is { } inner => RequiresLength(inner),
            _ => false,
        };
    }
}
