using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Reports what <see cref="AsyncResults"/> refuses: the result of each async method, abstract slot and local function at its
/// declaration, and of each async lambda and block whose task no written type gave, where it is written.
/// </summary>
internal sealed class AsyncResultAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        var clones = context.Model.Clones;

        foreach(var site in DeclarationSites.Of(context))
        {
            if(site.At is { } at && context.IsInSource(at) && AsyncResults.Refuses(site, clones))
            {
                var what = site.Kind == SiteKind.LocalFunctionResult ? $"async local function '{site.Name}'" : $"async method '{site.Name}'";
                context.Report(ProgramAnalysisDiagnostics.AsyncOwnedResult, at, [], new NameValue(what), DiagnosticSnapshot.Type(site.Type));
            }
        }

        foreach(var node in context.Nodes)
        {
            if(node is Expression closure && context.IsInSource(closure.Node) && AsyncResults.Refuses(closure, clones))
            {
                var what = closure is LambdaExpression ? "this async lambda" : "this async block";
                context.Report(ProgramAnalysisDiagnostics.AsyncOwnedResult, closure.Node, [closure], new NameValue(what), DiagnosticSnapshot.Type(Result(closure)));
            }
        }
    }

    private static IMistType Result(Expression closure)
    {
        var task = closure is LambdaExpression { Type: IFunctionType function } ? function.ReturnType : closure.Type;
        return ProgramModel.TaskResult.Of(task) ?? task;
    }
}