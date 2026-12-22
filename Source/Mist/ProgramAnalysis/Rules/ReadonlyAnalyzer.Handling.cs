using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Handling;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// The value a readonly parameter or local holds, under every other name it is given (readonly-contexts Requirement 22). A use
/// another readonly rule has refused is not reported again.
/// </summary>
internal sealed partial class ReadonlyAnalyzer
{
    private static void JudgeHandling(AnalysisContext context, PurityInference inference)
    {
        var promises = inference.Promises;

        foreach(var root in context.Bodies.Where(promises.HoldsReadonlyVariable))
        {
            foreach(var use in inference.Handling.UsesIn(root))
            {
                var broken = use.Held.Where(held => held.OnlyIf is null && HandlingPromises.IsPromised(held.Source))
                    .Select(held => held.Source).OrderBy(NameOf, StringComparer.Ordinal).FirstOrDefault();

                if(broken is not null && !context.HasReported(use.At) && !context.HasReported(use.Site))
                {
                    ReportUse(use, broken, context);
                }
            }
        }

        foreach(var broken in promises.Answers.Where(answer => context.Types.Contains(answer.Answering)))
        {
            if(broken.Kept.DeclarationNode is { } at)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.ReadonlySlotParameterChanged, at, [], new NameValue(broken.Kept.Name), new NameValue(broken.Member),
                    new NameValue(broken.Owner.Name), new EnumValue(Verb(broken.Kind)));
            }
        }

        foreach(var broken in promises.Closings.Where(closing => context.RootOf(closing.At) is not null && !context.HasReported(closing.At.Node)))
        {
            context.Report(
                ProgramAnalysisDiagnostics.ReadonlyValueClosed, broken.At.Node, [broken.At], DiagnosticSnapshot.Type(broken.Argument),
                new NameValue(broken.Promise.Parameter.Name), new NameValue(broken.Member), new EnumValue(Verb(broken.Promise.Kind)), new NameValue(Described(broken.Promise.Variable)));
        }
    }

    private static void ReportUse(HandlingUse use, object source, AnalysisContext context)
    {
        var name = new NameValue(NameOf(source));
        var holder = new NameValue(Described(source));
        var value = new NameValue(use.Value is LocalReferenceExpression local ? $"'{local.Local.Name}'" : "this value");

        switch(use)
        {
            case { Called: { } called }:
                context.Report(
                    ProgramAnalysisDiagnostics.ReadonlyValuePassed, use.At, [use.Value], value,
                    new NameValue(called.Member is null ? "a function value" : $"'{called.Name}'"), new EnumValue(Reason(use, called)), holder,
                    new EnumValue(called.IsAbstract ? "write that parameter 'readonly', or pass a copy" : "pass a copy, or declare that variable without 'readonly'"));
                break;

            case { Kind: HandlingKind.Kept }:
                context.Report(ProgramAnalysisDiagnostics.ReadonlyValueStored, use.At, [use.Value], value, new NameValue(use.By), holder, name);
                break;

            default:
                context.Report(ProgramAnalysisDiagnostics.ReadonlyValueChanged, use.At, [use.Value], new NameValue(use.By), holder, name);
                break;
        }
    }

    private static string Reason(HandlingUse use, CalledMember called)
    {
        return use.Inside switch
        {
            HandlingKind.Changed or HandlingKind.Formatted => "changes it",
            HandlingKind.Kept => "stores it where another name can change it",
            HandlingKind.PassedOn => "passes it on to code that may change it",
            _ => called.IsAbstract ? "does not declare that parameter 'readonly'" : "may change it or store it",
        };
    }

    private static string NameOf(object source)
    {
        return source is Parameter parameter ? parameter.Name : ((LocalVariable)source).Name;
    }

    private static string Described(object source)
    {
        return $"readonly {(source is Parameter ? "parameter" : "local variable")} '{NameOf(source)}'";
    }

    private static string Verb(HandlingKind kind)
    {
        return kind switch
        {
            HandlingKind.Kept => "stores",
            HandlingKind.PassedOn => "passes on",
            _ => "changes",
        };
    }
}