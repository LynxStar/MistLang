using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class TierInferenceAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        foreach(var root in context.Bodies)
        {
            var locals = LocalOwnership.For(root.Root);
            var refused = RefusedLeaves.For(root.Root, context);
            var reading = locals.Failures.Any(failure => locals.PatternOf(failure.Local) is not null) ? ReadingWrites(root.Root, context) : [];
            var returned = locals.Failures.Any() ? OwnershipAnalyzer.UnownedReturns(context, root).Select(pair => pair.Returned).ToHashSet<Expression>(ReferenceEqualityComparer.Instance) : [];
            var reported = locals.Failures.Any() ? ReportedElsewhere(root.Root) : [];
            var takers = locals.Failures.Any() ? Takers(root.Root, locals, context) : [];
            foreach(var (local, site, initializer) in locals.Failures.Where(failure => !refused.Contains(failure.Site) && !returned.Contains(failure.Site) && !reported.Contains(failure.Site)
                && !(failure.Site is InvocationExpression call && ThisTiers.ReceiverOf(call) is { } receiver && refused.Contains(receiver))
                && !(locals.PatternOf(failure.Local) is not null && reading.Contains(failure.Site))))
            {
                if(initializer is null && locals.Unproven(local) is null && locals.Of(local) == ThisTier.Owned && takers.TryGetValue(OwnershipAnalyzer.Unwrapped(site), out var taker))
                {
                    ReportTaken(context, locals.Selected(site).FirstOrDefault(leaf => OwnershipAnalyzer.Unwrapped(leaf) is LocalReferenceExpression { Local: var read } && ReferenceEquals(read, local)) ?? site, taker);
                    continue;
                }

                context.Report(ProgramAnalysisDiagnostics.NoTierFits, site.Node, [site], new NameValue(local.Name), new NameValue(Reason(locals, local, initializer)));
            }
        }
    }

    /// <summary>
    /// A local that can only be a lease (a pattern variable, or one whose lender is used again) and is moved into an owned
    /// destination is refused as every lease there is (ownership-v3 Requirement 6.5): the destination cannot take it.
    /// </summary>
    private static Dictionary<Expression, OwningUse> Takers(object root, LocalOwnership locals, AnalysisContext context)
    {
        var takers = new Dictionary<Expression, OwningUse>(ReferenceEqualityComparer.Instance);

        foreach(var use in OwningUses.Of(root, locals, new ThisTiers(), context.Model.Clones, context.Model.TypeInterner)
            .Where(use => use.Kind is UseKind.Store or UseKind.Argument or UseKind.Element or UseKind.Split or UseKind.Return))
        {
            foreach(var leaf in locals.Selected(use.Value).Prepend(use.Value))
            {
                _ = takers.TryAdd(OwnershipAnalyzer.Unwrapped(leaf), use);
            }
        }

        return takers;
    }

    private static void ReportTaken(AnalysisContext context, Expression site, OwningUse taker)
    {
        if(taker.Kind == UseKind.Return && context.MemberOf(site) is Method method)
        {
            context.Report(ProgramAnalysisDiagnostics.OwnedReturnNotOwned, site.Node, [site], new NameValue(method.Name), new NameValue(OwnershipAnalyzer.Unowned(site, method)));
            return;
        }

        context.Report(ProgramAnalysisDiagnostics.OwnedSourceNotOwned, site.Node, [site], new NameValue(taker.Destination), new NameValue(OwnershipAnalyzer.Unowned(site)));
    }

    /// <summary>
    /// A write through a pattern variable of a frozen or readonly-ref value is <see cref="LeaseWriteAnalyzer"/>'s one report, an
    /// exchange <see cref="ExchangeAnalyzer"/> refuses through one is its, and a change of an owned struct through one, which is
    /// a C# copy, is <see cref="ReceiverSites"/>'s, so the lease that cannot serve it is not refused a second time.
    /// </summary>
    private static HashSet<Expression> ReadingWrites(object root, AnalysisContext context)
    {
        var reading = new LeaseWrites(root, new ThisTiers());
        var nodes = BodyWalker.DescendantsAndSelf(root).ToList();
        var narrowed = ReceiverSites.PatternCopies(nodes);
        var sites = nodes.SelectMany(node => LeaseWrites.Of(node, context.MemberOf(node), context.Model.Clones))
            .Where(write => reading.Through(write.Location) is not null || Copied(write.Location, narrowed)).Select(write => write.Location)
            .Concat(nodes.OfType<Expression>().SelectMany(node => Exchanges.Written(node).Where(written => ExchangeAnalyzer.Refuses(context, node, written) || Copied(written, narrowed))))
            .ToHashSet<Expression>(ReferenceEqualityComparer.Instance);
        sites.UnionWith(nodes.OfType<InvocationExpression>().Where(call => ThisTiers.ReceiverOf(call) is { } receiver && ReceiverSites.Copied(receiver, narrowed) is not null));
        return sites;
    }

    /// <summary>
    /// A use of a local inside a closure that may not capture it is <see cref="EscapeAnalyzer"/>'s one report, and a use inside an
    /// exchange or store <see cref="ExchangeAnalyzer"/> refuses as one operand holding the other is that refusal's.
    /// </summary>
    private static HashSet<Expression> ReportedElsewhere(object root)
    {
        var found = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        var nodes = BodyWalker.DescendantsAndSelf(root).ToList();

        foreach(var node in nodes)
        {
            (var parameters, var inside) = node switch
            {
                LambdaExpression { IsStatic: false } lambda => (lambda.Parameters, Captures.Inside(lambda)),
                LocalFunctionStatement { Function.Modifiers.IsStatic: false } function => (function.Parameters, Captures.Inside(function)),
                _ => (null, null),
            };

            if(parameters is not null && inside is not null)
            {
                var own = Captures.OwnNames(parameters, inside);
                found.UnionWith(inside.OfType<LocalReferenceExpression>().Where(reference => !own.Contains(reference.Local) && EscapeAnalyzer.Refused(reference.Local, every: true)));
            }
        }

        foreach(var refused in ExchangeAnalyzer.Overlapping(nodes, _ => LocalOwnership.For(root)))
        {
            found.UnionWith(BodyWalker.DescendantsAndSelf(refused).OfType<Expression>());
        }

        return found;
    }

    private static bool Copied(Expression location, IReadOnlyDictionary<LocalVariable, Expression> narrowed)
    {
        return location is not LocalReferenceExpression && ReceiverSites.Copied(location, narrowed) is not null;
    }

    private static string Reason(LocalOwnership locals, LocalVariable local, Expression? initializer)
    {
        if(locals.Unproven(local) is { } source)
        {
            return $"the compiler cannot prove who owns its value, {Described(locals, source)}, so the local would be a shared reference, which an owned value never is. Give it an owned value, such as a construction, a clone or a call returning owned";
        }

        if(initializer is not null)
        {
            var path = OwnershipFlow.Spelled(initializer) ?? "the field";
            return $"its value '{path}' is an owned field whose holder this body does not track, so it grants no tier. Use the path itself where it is needed, as in '{path}.Member()', take it with ':=', or replace it with '=:'";
        }

        var needed = locals.Of(local);
        return Needed(local, needed);
    }

    private static string Described(LocalOwnership locals, Expression source)
    {
        return OwnershipAnalyzer.Unwrapped(source) switch
        {
            NewExpression creation => $"a construction of '{creation.Type.Name}' whose constructor lets 'this' escape",
            LocalReferenceExpression { Local: var bound } when locals.IsPatternVariable(bound) => $"the pattern variable '{bound.Name}'",
            LocalReferenceExpression { Local: var bound } => $"'{bound.Name}', which holds it at no tier",
            InvocationExpression { Method: { } callee } when TaskResult.IsDrop(callee) => "the result of awaiting a task, which another holder may await again",
            InvocationExpression { Method: { } callee } => $"the result of '{callee.Name}'",
            FieldReferenceExpression { Field: var field } => $"the field '{field.Name}'",
            MemberAccessExpression { Member: FieldResult { Field: var field } } => $"the field '{field.Name}'",
            _ => "this value",
        };
    }

    private static string Needed(LocalVariable local, ThisTier needed)
    {
        return ThisTiers.IsValue(local.Type) && needed <= ThisTier.ReadonlyRef
            ? "its type is a struct, which is lent as a copy, and its lender changes here while it is still used"
            : $"this use needs {ThisTiers.Display(needed)} access, and no tier from owned to readonly ref that its value can grant gives it";
    }
}