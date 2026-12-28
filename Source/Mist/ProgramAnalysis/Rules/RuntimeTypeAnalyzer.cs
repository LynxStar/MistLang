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

                case IsPatternExpression test:
                    CheckPattern(context, test.Pattern, test.Scrutinee);
                    break;

                case SwitchExpression selection:
                    foreach(var arm in selection.Arms)
                    {
                        CheckPattern(context, arm.Pattern, selection.Scrutinee);
                    }

                    break;

                case AsExpression { Kind: AsConversionKind.Narrowing or AsConversionKind.UnionExtraction } conversion
                    when new UnobservedLengths(context.Model.TypeInterner.Emitted).Find(conversion.TargetType, conversion.Operand.Type) is { } unobserved:
                    context.Report(BackendDiagnostics.UnsupportedSizedElementTest, conversion.Node, [conversion.Operand],
                        DiagnosticSnapshot.Type(unobserved));
                    break;
            }
        }
    }

    private static void CheckPattern(AnalysisContext context, Pattern root, Expression subject)
    {
        foreach(var (pattern, input, _) in PatternAnalyzer.Flatten(root, subject.Type, context.Model.TypeInterner))
        {
            var tested = pattern switch
            {
                TypeTestPattern test => test.NarrowedType,
                TuplePattern tuple => tuple.TestedType,
                _ => null,
            };

            if(!pattern.IsFailed && tested is not null && new UnobservedLengths(context.Model.TypeInterner.Emitted).Find(tested, input) is { } unobserved)
            {
                context.Report(BackendDiagnostics.UnsupportedSizedElementTest, pattern.Node, [subject], DiagnosticSnapshot.Type(unobserved));
                return;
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
}