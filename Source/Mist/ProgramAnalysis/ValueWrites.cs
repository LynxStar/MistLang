using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Whether running a member changes the value it is run on. A member that keeps no readonly promise need not: it may
/// only log, count in a static or change another object. A body that is not seen, an abstract slot's or a .NET
/// member's, is never known to write, so the answer does not depend on which types implement the slot. A struct
/// stored in the value is part of it, and an object a field refers to is not.
/// </summary>
internal static class ValueWrites
{
    public static bool By(object? member)
    {
        return ValueBody.Entered(member) is { } body && Reaches(body);
    }

    public static bool ThroughParameter(Method? callee, int slot)
    {
        return ValueBody.Lent(callee, slot, isPlace: true) is not { } body || Reaches(body);
    }

    public static bool ThroughReference(object? root, Expression source)
    {
        return root is null || Reaches(new ValueBody(root, source, true));
    }

    private static bool Reaches(ValueBody entry)
    {
        var returned = new ReturnedPlaces();
        var entered = new HashSet<ValueBody>();
        var pending = new Stack<ValueBody>([entry]);

        while(pending.TryPop(out var body))
        {
            if(!entered.Add(body))
            {
                continue;
            }

            var names = new ValueNames(body, returned);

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
        var (callee, arguments) = node switch
        {
            InvocationExpression call => (call.Signature, call.Arguments),
            NewExpression { Constructor: { } constructor } creation => (constructor, creation.Arguments),
            BinaryExpression { Operator: { } binary } expression => (binary, [expression.Left, expression.Right]),
            UnaryExpression { Operator: { } unary } expression => (unary, [expression.Operand]),
            CastExpression { Operator: { } conversion } expression => (conversion, [expression.Operand]),
            ImplicitConversionExpression { Operator: { } conversion } expression => (conversion, [expression.Operand]),
            _ => (null, []),
        };

        var handed = callee is null ? [] : names.Handed(callee, arguments);
        return Run(node, names).Where(body => body is not null).Concat(handed.Where(lent => lent.IsPlace || lent.Body is not null).Select(lent => lent.Body));
    }

    private static IEnumerable<ValueBody?> Run(object node, ValueNames names)
    {
        return node switch
        {
            InvocationExpression { Method: { Modifiers.IsStatic: false } method } call when IsMember(method) && names.IsReceiver(Operands.ReceiverOf(call)) => [ValueBody.Entered(method)],
            FunctionReferenceExpression { Method: { Modifiers.IsStatic: false } method } reference when IsMember(method) && names.IsReceiver(reference.Receiver) => [ValueBody.Entered(method)],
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

    private static bool IsMember(Method method)
    {
        return method.DeclaringType is not null || method.DeclaringBlock is not null;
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