using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class RefinementAnalyzer
{
    private static void JudgeLent(AnalysisContext context)
    {
        var chains = context.Types.OfType<ConcreteType>().SelectMany(type => type.ConstructorsList)
            .Where(constructor => constructor.DeclarationNode is { } declared && context.IsInSource(declared));
        var calls = context.Nodes.Where(node => node is not InvocationExpression call || !context.HasFailure(call.Receiver));
        foreach(var node in calls.Concat(chains))
        {
            foreach(var (lent, reference) in LentStorage.Of(node))
            {
                NeedKept(context, lent, reference, LentStorage.IsCall(node));
            }
        }

        foreach(var root in context.Bodies.Where(root => LentStorage.LendsReturns(root.Member)))
        {
            foreach(var returned in context.GraphOf(root).Blocks.SelectMany(block => block.Steps).Select(step => step.Node).OfType<ReturnStatement>().Distinct())
            {
                if(returned is { IsRef: true, Value: { } value, TargetType: { } target })
                {
                    NeedKept(context, value, target, called: false);
                }
            }
        }
    }

    private static bool Owes(Expression lent, IMistType holder, IMistType reference)
    {
        return lent.Type is not ErrorType && StorageLocations.NotALocation(SlotBorrowArguments.Location(lent)) is null
            && Assignability.JudgeByReference(holder, reference) is null;
    }

    private static void NeedKept(AnalysisContext context, Expression lent, IMistType reference, bool called)
    {
        var holder = LentStorage.Holder(lent);
        if(!Owes(lent, holder, reference) || (called && LentStorage.ReadsCall(holder, reference)) || LentStorage.Keeps(holder, reference))
        {
            return;
        }

        var predicate = new NameValue(RefinementFindings.Describe(holder));
        if(Requirement.IsAnonymous(holder))
        {
            var name = new NameValue(RefinementFindings.Display(lent));
            context.Report(ProgramAnalysisDiagnostics.ConstraintUnproven, lent.Node, [lent], name, predicate, name, RefinementFindings.Case(null));
        }
        else if(Requirement.Refined(reference) is not null)
        {
            context.Report(
                ProgramAnalysisDiagnostics.RefinementNotImplied, lent.Node, [lent], RefinementFindings.Snapshot(reference), RefinementFindings.Snapshot(holder),
                new NameValue(RefinementFindings.Describe(reference)), predicate, RefinementFindings.Case(null));
        }
        else
        {
            context.Report(
                ProgramAnalysisDiagnostics.RefinementUnproven, lent.Node, [lent], RefinementFindings.Snapshot(reference), RefinementFindings.Snapshot(holder), predicate,
                RefinementFindings.Case(null));
        }
    }

    private sealed partial class Proving
    {
        private static bool OwesKept(object call)
        {
            return LentStorage.Of(call).Any(pair => LentStorage.ReadsCall(LentStorage.Holder(pair.Lent), pair.Reference));
        }

        // What the callee may leave in the holder is a local of the reference's type, its bounds read as the call binds
        // them, and it meets the holder as an assignment would. A name of the callee's that the call passes no value
        // for binds nothing, so its bound states nothing.
        public void NeedKept(FactState state, object call)
        {
            var (arguments, signature, receiver) = Called(call);
            var callee = signature?.SourceDeclaration ?? signature;
            Reading? reading = null;

            foreach(var (lent, reference) in LentStorage.Of(call))
            {
                var holder = LentStorage.Holder(lent);
                if(!Owes(lent, holder, reference) || !LentStorage.ReadsCall(holder, reference))
                {
                    continue;
                }

                reading ??= Reading.Of(state, arguments, callee, ArgumentClosing.HasPack(callee?.ParametersList), this, receiver);
                var left = new LocalVariable(RefinementFindings.Display(lent), reference);
                var after = state;
                var value = FactReading.Fresh(ref after, reference, left.Name, lent.Node);

                foreach(var bound in LentStorage.Bounds(reference))
                {
                    var read = after;
                    var limit = ContractReader.Limit(bound, named => passed(named.Named) && passed(named.Receiver?.Parameter)
                        ? ReadSymbol(ref read, named, lent, reading, Measured(receiver)) : null);
                    var fact = limit is null ? null
                        : RealRequirement.KindOf(reference) is not { } kind ? ContractReader.Compare(new Term(value), bound.Kind, limit)
                        : bound.Operand is null ? RealFacts.Bound(kind, new Term(value), bound.Kind, limit) : null;
                    if(fact is not null)
                    {
                        after = read with { Bag = read.Bag.Add(fact) };
                    }
                }

                after = after with { Bindings = after.Bindings.Set(left, value) };
                Need(after, new LocalReferenceExpression(lent.Node, left), holder, lent, onConstraint: Requirement.IsAnonymous(holder) ? left.Name : null, plain: PlainEntry.None);
            }

            bool passed(object? name)
            {
                return name is Parameter parameter && callee?.ParametersList.Contains(parameter) == true
                    ? reading!.Argument(parameter) is not null
                    : name is null || !ReferenceEquals(name, callee?.DeclaringBlock?.Receiver);
            }
        }

        private static (IReadOnlyList<Expression> Arguments, Method? Signature, Expression? Receiver) Called(object call)
        {
            return call switch
            {
                InvocationExpression invocation => (invocation.Arguments, invocation.Signature, (invocation.Receiver as MemberAccessExpression)?.Receiver),
                NewExpression creation => (creation.Arguments, creation.Constructor, null),
                Constructor chaining => (chaining.ChainArgumentsList, chaining.ChainedConstructor, null),
                _ => ([], null, null),
            };
        }
    }
}