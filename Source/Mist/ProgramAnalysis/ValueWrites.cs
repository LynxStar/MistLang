using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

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
        return Entered(member) is { } body && Reaches(body);
    }

    public static bool ThroughParameter(Method? callee, int slot)
    {
        return Lent(callee, slot, isPlace: true) is not { } body || Reaches(body);
    }

    public static bool ThroughReference(object? root, LocalVariable reference)
    {
        return root is null || Reaches(new ValueBody(root, reference, true));
    }

    private static bool Reaches(ValueBody entry)
    {
        var entered = new HashSet<ValueBody>();
        var pending = new Stack<ValueBody>([entry]);

        while(pending.TryPop(out var body))
        {
            if(!entered.Add(body))
            {
                continue;
            }

            var names = new ValueNames(body);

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

        return Run(node, names).Where(body => body is not null).Concat(Enumerable.Range(0, callee is null ? 0 : arguments.Count).SelectMany(i => Handed(callee!, arguments, i, names)));
    }

    private static IEnumerable<ValueBody?> Handed(Method callee, IReadOnlyList<Expression> arguments, int index, ValueNames names)
    {
        var slot = ValuePack.SlotOf(callee.ParametersList, arguments.Count, index);

        if(slot < 0 || slot >= callee.ParametersList.Count)
        {
            return [];
        }

        if(callee.ParametersList[slot].Modifier.IsRef)
        {
            return !callee.ParametersList[slot].Modifier.IsReadonly && names.IsPlace(arguments[index]) ? [Lent(callee, slot, isPlace: true)] : [];
        }

        return names.IsShared(arguments[index]) && Lent(callee, slot, isPlace: false) is { } body ? [body] : [];
    }

    private static IEnumerable<ValueBody?> Run(object node, ValueNames names)
    {
        return node switch
        {
            InvocationExpression { Method: { Modifiers.IsStatic: false } method } call when IsMember(method) && names.IsReceiver(Operands.ReceiverOf(call)) => [Entered(method)],
            FunctionReferenceExpression { Method: { Modifiers.IsStatic: false } method } reference when IsMember(method) && names.IsReceiver(reference.Receiver) => [Entered(method)],
            PropertyReferenceExpression { Property: { Modifiers.IsStatic: false } property } when names.IsReceiver(null) => Accessed(node, property, names),
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers.IsStatic: false } property } } access when names.IsReceiver(access.Receiver) => Accessed(node, property, names),
            ExtensionPropertyAccessExpression { Property: { Modifiers.IsStatic: false } property } extension when names.IsReceiver(extension.Receiver) => Accessed(node, property, names),
            IndexExpression index when names.IsReceiver(index.Receiver) =>
            [
                names.Reads(node) ? Entered(index.Indexer) : null,
                names.Writes(node) ? Entered(index.Indexer, setter: true) : null,
                Entered(index.FromEnd?.Count), Entered(index.Slice?.Count), Entered(index.Slice?.Indexer), Entered(index.Slice?.Method),
            ],
            ForEachStatement loop when names.IsReceiver(loop.Collection) => [Entered(loop.GetEnumerator)],
            IsPatternExpression test when names.IsReceiver(test.Scrutinee) => Read(test.Pattern).Select(member => Entered(member)),
            SwitchExpression choice when names.IsReceiver(choice.Scrutinee) => choice.Arms.SelectMany(arm => Read(arm.Pattern)).Select(member => Entered(member)),
            _ => [],
        };
    }

    private static bool IsMember(Method method)
    {
        return method.DeclaringType is not null || method.DeclaringBlock is not null;
    }

    private static IEnumerable<ValueBody?> Accessed(object node, Property property, ValueNames names)
    {
        return [names.Reads(node) ? Entered(property) : null, names.Writes(node) ? Entered(property, setter: true) : null];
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

    private static ValueBody? Entered(object? member, bool setter = false)
    {
        return member switch
        {
            Method method => Seen(method.DeclaringType, method.SourceDeclaration?.Body ?? method.Body, (method.SourceDeclaration ?? method).DeclaringBlock?.Receiver),
            Property property => Seen(property.DeclaringType, BodyOf(setter ? property.Setter : property.Getter), property.DeclaringBlock?.Receiver),
            Indexer indexer => Seen(indexer.DeclaringType, BodyOf(setter ? indexer.Setter : indexer.Getter), null),
            _ => null,
        };
    }

    private static object? BodyOf(PropertyAccessor? accessor)
    {
        return (object?)accessor?.Body ?? accessor?.ExpressionBody;
    }

    private static ValueBody? Lent(Method? callee, int slot, bool isPlace)
    {
        var declaration = callee?.SourceDeclaration ?? callee;
        return declaration is null || slot >= declaration.ParametersList.Count
            ? null
            : Seen(declaration.DeclaringType, declaration.Body, declaration.ParametersList[slot], isPlace);
    }

    private static ValueBody? Seen(MemberType? declaring, object? body, object? value, bool isPlace = false)
    {
        return body is null || declaring is AbstractType ? null : new ValueBody(body, value, isPlace);
    }
}