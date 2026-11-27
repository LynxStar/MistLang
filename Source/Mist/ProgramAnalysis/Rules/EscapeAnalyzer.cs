using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class EscapeAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        foreach(var root in context.Bodies)
        {
            JudgeFrames(context, root);
        }

        foreach(var node in context.Nodes)
        {
            switch(node)
            {
                case LambdaExpression { IsStatic: false } lambda:
                    JudgeCaptures(context, "lambda", Captures.OwnNames(lambda.Parameters, Captures.Inside(lambda)), Captures.Inside(lambda));
                    break;

                case LocalFunctionStatement { Function.Modifiers.IsStatic: false } function:
                    JudgeCaptures(context, "local function", Captures.OwnNames(function.Parameters, Captures.Inside(function)), Captures.Inside(function));
                    break;
            }
        }
    }

    private static void JudgeCaptures(
        AnalysisContext context, string closure, HashSet<LocalVariable> own, IReadOnlyList<object> inside)
    {
        foreach(var reference in inside.OfType<LocalReferenceExpression>())
        {
            if(own.Contains(reference.Local))
            {
                continue;
            }

            var (kind, reason) = Why(reference.Local);

            if(kind is not null)
            {
                context.Report(ProgramAnalysisDiagnostics.CapturedBinding, reference.Node, [reference], new EnumValue(kind), new NameValue(reference.Local.Name), new EnumValue(closure), new NameValue(reason));
            }
        }
    }

    internal static (string? Kind, string Reason) Why(LocalVariable local)
    {
        if(RefStructs.Is(local.Type))
        {
            return ("ref struct", "a ref struct cannot live on the heap");
        }

        return DeclarationTiers.Honoured(local, OwnedSlots.Clones) switch
        {
            OwnershipKind.Owned => ("owned", "ownership transfer cannot be honoured by a closure"),
            OwnershipKind.Borrowed => ("borrowed", "its lease is bounded to the current scope"),
            OwnershipKind.Frozen => ("frozen", "its lease is bounded to the current scope"),
            _ when local.IsRef => ("readonly ref", "a reference cannot outlive its frame"),
            _ => (null, ""),
        };
    }
}