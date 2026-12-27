using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Whether running a member changes the value it is run on. A member that keeps no readonly promise need not: it may
/// only log, count in a static or change another object. A member whose body <see cref="ValueBody"/> does not see is never
/// known to write, so the answer does not depend on which types implement a slot. A struct stored in the value is part of
/// it, and an object a field refers to is not.
/// </summary>
internal static class ValueWrites
{
    public static bool By(FlowGraphs flowGraphs, object? member)
    {
        return ValueBody.Entered(member) is { } body && Reaches(flowGraphs, body);
    }

    public static bool ThroughParameter(FlowGraphs flowGraphs, Method? callee, int slot)
    {
        return ValueBody.Lent(callee, slot, isPlace: true) is not { } body || Reaches(flowGraphs, body);
    }

    public static bool ThroughReference(FlowGraphs flowGraphs, object? root, Expression source)
    {
        return root is null || Reaches(flowGraphs, new ValueBody(root, source, true));
    }

    /// <summary>
    /// The nodes of <paramref name="root"/>, its nested functions included, that write the storage of a local declared in it.
    /// </summary>
    public static IEnumerable<object> To(FlowGraphs flowGraphs, object root, LocalVariable local)
    {
        var returned = new ReturnedNames();
        var names = new ValueNames(flowGraphs, new ValueBody(root, local, true), returned);
        return names.Nodes.Where(node => ValueNames.Stores(node).Any(names.IsPlace)
            || Calls(node, names).Any(called => called is not { } next || Reaches(flowGraphs, next, returned)));
    }

    private static bool Reaches(FlowGraphs flowGraphs, ValueBody entry, ReturnedNames? known = null)
    {
        var returned = known ?? new ReturnedNames();
        var entered = new HashSet<ValueBody>();
        var pending = new Stack<ValueBody>([entry]);

        while(pending.TryPop(out var body))
        {
            if(!entered.Add(body))
            {
                continue;
            }

            var names = new ValueNames(flowGraphs, body, returned);

            foreach(var node in names.Nodes)
            {
                if(ValueNames.Stores(node).Any(names.IsPlace))
                {
                    return true;
                }

                foreach(var called in Calls(node, names))
                {
                    if(called is not { } next)
                    {
                        return true;
                    }

                    pending.Push(next);
                }
            }
        }

        return false;
    }

    private static IEnumerable<ValueBody?> Calls(object node, ValueNames names)
    {
        return Run(node, names).Where(body => body is not null).Concat(names.Handed(node).Where(lent => lent.IsPlace || lent.Body is not null).Select(lent => lent.Body));
    }

    private static IEnumerable<ValueBody?> Run(object node, ValueNames names)
    {
        return node switch
        {
            InvocationExpression { Method: { Modifiers.IsStatic: false } method } call when ValueBody.IsMember(method) && names.IsReceiver(Operands.ReceiverOf(call)) => [ValueBody.Entered(method)],
            FunctionReferenceExpression { Method: { Modifiers.IsStatic: false } method } reference when ValueBody.IsMember(method) && names.IsReceiver(reference.Receiver) => [ValueBody.Entered(method)],
            PropertyReferenceExpression { Property: { Modifiers.IsStatic: false } property } when names.IsReceiver(null) => Accessed(node, property, names),
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers.IsStatic: false } property } } access when names.IsReceiver(access.Receiver) => Accessed(node, property, names),
            ExtensionPropertyAccessExpression { Property: { Modifiers.IsStatic: false } property } extension when names.IsReceiver(extension.Receiver) => Accessed(node, property, names),
            IndexExpression index when names.IsReceiver(index.Receiver) =>
            [
                names.Reads(node) || index.Indexer?.Modifiers.IsRef == true ? ValueBody.Entered(index.Indexer) : null,
                names.Writes(node) ? ValueBody.Entered(index.Indexer, setter: true) : null,
                ValueBody.Entered(index.FromEnd?.Count), ValueBody.Entered(index.Slice?.Count), ValueBody.Entered(index.Slice?.Indexer), ValueBody.Entered(index.Slice?.Method),
            ],
            ForEachStatement loop when names.IsReceiver(loop.Collection) => [ValueBody.Entered(loop.GetEnumerator)],
            IsPatternExpression test when names.IsReceiver(test.Scrutinee) => Read(test.Pattern).Select(member => ValueBody.Entered(member)),
            SwitchExpression choice when names.IsReceiver(choice.Scrutinee) => choice.Arms.SelectMany(arm => Read(arm.Pattern)).Select(member => ValueBody.Entered(member)),
            _ => [],
        };
    }

    private static IEnumerable<ValueBody?> Accessed(object node, Property property, ValueNames names)
    {
        return [names.Reads(node) || property.Modifiers.IsRef ? ValueBody.Entered(property) : null, names.Writes(node) ? ValueBody.Entered(property, setter: true) : null];
    }

    private static IEnumerable<object?> Read(Pattern pattern)
    {
        return pattern switch
        {
            PropertyPattern properties => properties.Subpatterns.Select(PatternCalls.GetterOf),
            ListPattern list => PatternCalls.Of(list),
            ConjunctionPattern conjunction => conjunction.Operands.SelectMany(Read),
            DisjunctionPattern disjunction => disjunction.Operands.SelectMany(Read),
            NegatedPattern negated => Read(negated.Operand),
            _ => [],
        };
    }
}