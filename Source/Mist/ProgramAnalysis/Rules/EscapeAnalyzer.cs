using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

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

        var tiers = new ThisTiers();

        foreach(var node in context.Nodes)
        {
            switch(node)
            {
                case LambdaExpression lambda:
                    if(lambda.IsStatic || !JudgeCaptures(context, lambda, "lambda", Captures.OwnNames(lambda.Parameters, Captures.Inside(lambda)), Captures.Inside(lambda), every: true))
                    {
                        JudgeContextCapture(context, lambda);
                    }

                    break;

                case FunctionReferenceExpression reference:
                    JudgeContextCapture(context, reference);
                    break;

                case LocalFunctionStatement { Function.Modifiers.IsStatic: false } function:
                    _ = JudgeCaptures(context, null, "local function", Captures.OwnNames(function.Parameters, Captures.Inside(function)), Captures.Inside(function), every: true);
                    JudgeSpentThis(context, function, tiers);
                    break;

                case AsyncBlockExpression or AsyncExpression:
                    var task = (Expression)node;
                    var body = BodyWalker.DescendantsAndSelf(AsyncUses.Body(task)!).ToList();
                    _ = JudgeCaptures(context, task, "task body", Captures.OwnNames([], body), body, every: false, AsyncUses.Admitted(task, tiers));
                    break;
            }
        }
    }

    /// <summary>
    /// A closure is a second holder of everything it captures, so it never holds an owned value or a lease of one,
    /// whatever tier the local has (ownership-v3 Requirements 2.5 and 12.3), nor <c>this</c> of an owned value; a
    /// local function may read <c>this</c> (local-functions Requirement 3.4) but not consume it, since its call would spend it
    /// where the member that holds it cannot see it. A task body may use what its task lends (<see cref="AsyncUses"/>). One
    /// capture is one mistake, so each captured local is reported once per closure.
    /// </summary>
    private static bool JudgeCaptures(
        AnalysisContext context, Expression? closure, string kind, HashSet<LocalVariable> own, IReadOnlyList<object> inside, bool every,
        IReadOnlySet<object>? admitted = null)
    {
        var reported = false;
        foreach(var reference in inside.OfType<LocalReferenceExpression>().Where(reference => !own.Contains(reference.Local) && admitted?.Contains(reference) != true)
            .DistinctBy(reference => reference.Local))
        {
            var (discipline, reason) = Why(reference.Local);

            if(discipline is not null && Refused(reference.Local, every))
            {
                context.Report(ProgramAnalysisDiagnostics.CapturedBinding, reference.Node, [reference], new EnumValue(discipline), new NameValue(reference.Local.Name), new EnumValue(kind), new NameValue(reason));
                reported = true;
            }
        }

        if(closure is not null && context.OwnerOf(closure) is { } owner && OwnedTypes.IsOwnedValue(owner, context.Model.Clones) && ReachesThis(closure, inside, admitted))
        {
            context.Report(ProgramAnalysisDiagnostics.CapturedBinding, closure.Node, [closure], new EnumValue("owned"), new NameValue("this"), new EnumValue(kind), new NameValue(OwnedValue));
            reported = true;
        }

        return reported;
    }

    /// <summary>
    /// A function value whose body reads an Owned_Value from context captures the Lease that read is (ownership-v3
    /// Requirement 20.6), which Requirement 2.5 refuses where the value is made, whenever it would be called.
    /// </summary>
    private static void JudgeContextCapture(AnalysisContext context, Expression closure)
    {
        if(FlowGraphs.Shared.Reads.CaptureAt(closure) is { } capture)
        {
            context.Report(ProgramAnalysisDiagnostics.CapturedBinding, closure.Node, [closure], new EnumValue(ThisTiers.Display(capture.Tier)), new NameValue(capture.Lender),
                new EnumValue(capture.Closure), new NameValue($"'{capture.Read.Through}' reads it from context as a {TypeDisplay.Mist(capture.Read.Key)}, and the {capture.Closure} would hold that lease wherever it is called"));
        }
    }

    private static void JudgeSpentThis(AnalysisContext context, LocalFunctionStatement function, ThisTiers tiers)
    {
        if(context.OwnerOf(function) is not { } owner || !OwnedTypes.IsOwnedValue(owner, context.Model.Clones))
        {
            return;
        }

        var built = context.MemberOf(function) is Constructor;
        foreach(var spent in Captures.Inside(function).OfType<InvocationExpression>().Where(call => SpendsThis(call, tiers, built)))
        {
            context.Report(ProgramAnalysisDiagnostics.CapturedBinding, spent.Node, [spent], new EnumValue("owned"), new NameValue("this"), new EnumValue("local function"), new NameValue(OwnedValue));
        }
    }

    private static bool SpendsThis(InvocationExpression call, ThisTiers tiers, bool built)
    {
        return call.Method is { Modifiers.IsStatic: false } callee && (callee.DeclaringType is not null || callee.DeclaringBlock is not null)
            && (call.Receiver is MethodReferenceExpression || (ThisTiers.ReceiverOf(call) is { } receiver && OwnershipAnalyzer.Unwrapped(receiver) is ThisExpression))
            && (ThisTiers.DropsReceiver(callee) || (!built && tiers.Required(callee) == ThisTier.Owned));
    }

    private static bool ReachesThis(Expression closure, IReadOnlyList<object> inside, IReadOnlySet<object>? admitted)
    {
        return admitted is null
            ? ThisReach.Reaches(closure is LambdaExpression lambda ? (object?)lambda.Body ?? lambda.Result! : closure)
            : inside.Any(node => AsyncUses.ReachesThis(node) && !admitted.Contains(node));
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
            _ when LocalOwnership.IsClauseLease(local) => ("borrowed", "its lease is bounded to the current scope"),
            _ when OwnedSlots.IsOwnedValue(local.Type) => ("owned", OwnedValue),
            _ => (null, ""),
        };
    }
}