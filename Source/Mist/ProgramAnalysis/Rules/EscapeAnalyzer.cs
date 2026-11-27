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
                    JudgeCaptures(context, lambda, "lambda", Captures.OwnNames(lambda.Parameters, Captures.Inside(lambda)), Captures.Inside(lambda), every: true);
                    break;

                case LocalFunctionStatement { Function.Modifiers.IsStatic: false } function:
                    JudgeCaptures(context, null, "local function", Captures.OwnNames(function.Parameters, Captures.Inside(function)), Captures.Inside(function), every: true);
                    break;

                case AsyncBlockExpression block:
                    var body = BodyWalker.DescendantsAndSelf(block.Body).ToList();
                    JudgeCaptures(context, block, "task body", Captures.OwnNames([], body), body, every: false);
                    break;

                case AsyncExpression lifted:
                    var operand = BodyWalker.DescendantsAndSelf(lifted.Operand).ToList();
                    JudgeCaptures(context, lifted, "task body", Captures.OwnNames([], operand), operand, every: false);
                    break;
            }
        }
    }

    /// <summary>
    /// A closure is a second holder of everything it captures, so it never holds an owned value or a lease of one,
    /// whatever tier the local has (ownership-v3 Requirements 2.5 and 12.3), nor <c>this</c> of an owned value; a
    /// local function may read <c>this</c> (local-functions Requirement 3.4). One capture is one mistake, so each
    /// captured local is reported once per closure.
    /// </summary>
    private static void JudgeCaptures(
        AnalysisContext context, Expression? closure, string kind, HashSet<LocalVariable> own, IReadOnlyList<object> inside, bool every)
    {
        foreach(var reference in inside.OfType<LocalReferenceExpression>().Where(reference => !own.Contains(reference.Local)).DistinctBy(reference => reference.Local))
        {
            var (discipline, reason) = Why(reference.Local);

            if(discipline is not null && Refused(reference.Local, every))
            {
                context.Report(ProgramAnalysisDiagnostics.CapturedBinding, reference.Node, [reference], new EnumValue(discipline), new NameValue(reference.Local.Name), new EnumValue(kind), new NameValue(reason));
            }
        }

        if(closure is not null && context.OwnerOf(closure) is { } owner && OwnedTypes.IsOwnedValue(owner, context.Model.Clones) && ThisReach.Reaches(Body(closure)))
        {
            context.Report(ProgramAnalysisDiagnostics.CapturedBinding, closure.Node, [closure], new EnumValue("owned"), new NameValue("this"), new EnumValue(kind), new NameValue(OwnedValue));
        }
    }

    private static object Body(Expression closure)
    {
        return closure switch
        {
            LambdaExpression lambda => (object?)lambda.Body ?? lambda.Result!,
            AsyncBlockExpression block => block.Body,
            AsyncExpression lifted => lifted.Operand,
            _ => closure,
        };
    }

    private const string OwnedValue = "an owned value has exactly one holder, and the closure would be another";

    internal static bool Refused(LocalVariable local, bool every)
    {
        return Why(local).Kind switch
        {
            null => false,
            "ref struct" => every,
            "readonly ref" => every || OwnedSlots.IsOwnedValue(local.Type),
            _ => true,
        };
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
            _ when OwnedSlots.IsOwnedValue(local.Type) => ("owned", OwnedValue),
            _ => (null, ""),
        };
    }
}