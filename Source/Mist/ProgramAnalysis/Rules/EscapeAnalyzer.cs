using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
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
        var isOwnedValue = classifyOwnedValue;

        foreach(var reference in inside.OfType<LocalReferenceExpression>())
        {
            if(own.Contains(reference.Local))
            {
                continue;
            }

            var (kind, reason) = Why(reference.Local, isOwnedValue);

            if(kind is not null)
            {
                context.Report(ProgramAnalysisDiagnostics.CapturedBinding, reference.Node, [reference], new EnumValue(kind), new NameValue(reference.Local.Name), new EnumValue(closure), new NameValue(reason));
            }
        }

        bool classifyOwnedValue(IMistType type)
        {
            return OwnedTypes.IsOwnedValue(type, context.Model.Clones);
        }
    }

    internal static (string? Kind, string Reason) Why(LocalVariable local, Func<IMistType, bool> isOwnedValue)
    {
        var refStruct = RefStructs.Is(local.Type);

        if((refStruct || local.IsRef) && !isOwnedValue(local.Type)
            && !LocalTiers.TracksLease(local, BodyTiers.Written(local)))
        {
            return refStruct
                ? ("ref struct", "a ref struct cannot live on the heap")
                : ("readonly ref", "a reference cannot outlive its frame");
        }

        return (null, "");
    }
}