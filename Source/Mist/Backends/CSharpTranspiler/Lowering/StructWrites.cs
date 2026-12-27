using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Whether code changes one struct value: the one a getter runs on, or the one a local holds.
/// <see cref="ReadonlyInference"/> answers a wider question, because it also refuses a write to storage the struct only
/// refers to. A member whose body is not known counts as writing, and so does a use no rule here follows.
/// </summary>
internal static class StructWrites
{
    public static bool ByGetter(Property property)
    {
        return Reached(new Stack<object>([property]));
    }

    public static bool ByMember(object member)
    {
        var filled = member switch
        {
            Property { DeclaringType: AbstractType } property => ReadonlyInference.Declared(property.Getter, property.Modifiers),
            Indexer { DeclaringType: AbstractType } indexer => ReadonlyInference.Declared(indexer.Getter, indexer.Modifiers),
            _ => null as MemberModifiers?,
        };
        return filled is { IsReadonly: false, IsPure: false } || Reached(new Stack<object>([member]));
    }

    public static IEnumerable<object> Members(IndexExpression index)
    {
        return new object?[] { index.Indexer, index.FromEnd?.Count, index.Slice?.Count, index.Slice?.Indexer, index.Slice?.Method }.OfType<object>();
    }

    public static bool To(LocalVariable local, IEnumerable<object> code)
    {
        var members = new Stack<object>();
        return code.Any(root => Changes(root, local, members)) || Reached(members);
    }

    private static bool Reached(Stack<object> members)
    {
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        while(members.TryPop(out var member))
        {
            if(seen.Add(member) && Writes(member, members))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Writes(object member, Stack<object> members)
    {
        var (code, modifiers, owner) = member switch
        {
            Property property => ((object?)property.Getter, ReadonlyInference.Declared(property.Getter, property.Modifiers), property.DeclaringType),
            Indexer indexer => (indexer.Getter, ReadonlyInference.Declared(indexer.Getter, indexer.Modifiers), indexer.DeclaringType),
            Method method => (method.SourceDeclaration ?? method, method.Modifiers, method.DeclaringType),
            _ => (null, new MemberModifiers(), null),
        };
        if(modifiers.IsReadonly || modifiers.IsPure || owner is { IsReadonly: true } or ClassType || code is PropertyAccessor { IsAuto: true })
        {
            return false;
        }

        var roots = code is null ? [] : ReadonlyInference.Roots(code).ToList();
        return owner is AbstractType || roots.Count == 0 || roots.Exists(root => Changes(root, null, members));
    }

    private static bool Changes(object root, LocalVariable? local, Stack<object> members)
    {
        var nodes = BodyWalker.DescendantsAndSelf(root).ToList();
        var receivers = nodes.OfType<Expression>().Select(ReceiverOf).OfType<ThisExpression>().ToHashSet<object>(ReferenceEqualityComparer.Instance);
        foreach(var node in nodes)
        {
            if((local is null && node is ThisExpression && !receivers.Contains(node))
                || UnseenWrites.Stores(node, EmissionFlow.Graphs.Compounds).Any(store => Stores(store.Target, local)) || Lends(node, local))
            {
                return true;
            }

            foreach(var member in Run(node, local))
            {
                members.Push(member);
            }
        }

        return false;
    }

    private static Expression? ReceiverOf(Expression expression)
    {
        return expression switch
        {
            MemberAccessExpression access => access.Receiver,
            ExtensionPropertyAccessExpression access => access.Receiver,
            IndexExpression index => index.Receiver,
            InvocationExpression call => Operands.ReceiverOf(call),
            _ => null,
        };
    }

    private static IEnumerable<object> Run(object node, LocalVariable? local)
    {
        return node switch
        {
            InvocationExpression { Method: { } method } call when RunsOn(Operands.ReceiverOf(call), IsInstance(method), local) => [method],
            FunctionReferenceExpression { Method: var method } function when RunsOn(function.Receiver, IsInstance(method), local) => [method],
            PropertyReferenceExpression { Property: var property } when RunsOn(null, !property.Modifiers.IsStatic, local) => [property],
            MemberAccessExpression { Member: PropertyResult { Property: var property } } access when Holds(access.Receiver, local) => [property],
            ExtensionPropertyAccessExpression access when Holds(access.Receiver, local) => [access.Property],
            IndexExpression index when Holds(index.Receiver, local) => Members(index),
            CloneExpression clone when Holds(clone.Source, local) && PurityJudge.CloneOf(clone.Type) is { } method => [method],
            IsPatternExpression test when Holds(test.Scrutinee, local) => Tested([test.Pattern]),
            SwitchExpression choice when Holds(choice.Scrutinee, local) => Tested(choice.Arms.Select(arm => arm.Pattern)),
            _ => [],
        };
    }

    private static IEnumerable<object> Tested(IEnumerable<Pattern> patterns)
    {
        return patterns.SelectMany(BodyWalker.DescendantsAndSelf).SelectMany(node => node switch
        {
            PropertySubpattern part when PatternCalls.GetterOf(part) is { } getter => [getter],
            ListPattern list => PatternCalls.Of(list),
            _ => [],
        });
    }

    private static bool Lends(object node, LocalVariable? local)
    {
        return node switch
        {
            InvocationExpression { Method.Name: "Drop" } call when Holds(Operands.ReceiverOf(call), local) => true,
            Expression call and (InvocationExpression or NewExpression) => BodyHolders.Arguments(call) is var (arguments, parameters)
                && arguments!.Where((argument, at) => Stores(argument, local)
                    && (parameters?.ElementAtOrDefault(at) is not { } parameter || LendingConvention.PassesLocation(parameter))).Any(),
            LocalDeclarationStatement { Initializer: { } source } => LendingConvention.LendsStorage(source.Type) && Owns(source, local),
            ForEachStatement loop => Holds(loop.Collection, local),
            SpreadExpression spread => Holds(spread.Operand, local),
            WithBlockStatement scope => Holds(scope.Value, local),
            IsPatternExpression test => Owns(test.Scrutinee, local) && LendsMatched([test.Pattern]),
            SwitchExpression choice => Owns(choice.Scrutinee, local) && LendsMatched(choice.Arms.Select(arm => arm.Pattern)),
            _ => false,
        };
    }

    private static bool LendsMatched(IEnumerable<Pattern> patterns)
    {
        return patterns.SelectMany(BodyWalker.DescendantsAndSelf).OfType<Pattern>().Any(pattern => pattern is TypeTestPattern { MovesScrutinee: true } or TuplePattern { MovesScrutinee: true }
            || (pattern.Binding is { } binding && LendingConvention.LendsStorage(binding.Type)));
    }

    private static bool Stores(Expression target, LocalVariable? local)
    {
        return Owns(target, local) || Operands.Unwrapped(target) switch
        {
            PropertyReferenceExpression property => local is null && !property.Property.Modifiers.IsStatic,
            MemberAccessExpression { Member: PropertyResult } access => Holds(access.Receiver, local),
            ExtensionPropertyAccessExpression access => Holds(access.Receiver, local),
            IndexExpression index => Holds(index.Receiver, local),
            _ => false,
        };
    }

    private static bool IsInstance(Method method)
    {
        return !method.Modifiers.IsStatic && (method.DeclaringType is not null || method.DeclaringBlock is not null);
    }

    private static bool RunsOn(Expression? receiver, bool instance, LocalVariable? local)
    {
        return receiver is null ? local is null && instance : Holds(receiver, local);
    }

    private static bool Holds(Expression? receiver, LocalVariable? local)
    {
        return receiver is not null && !TypeNameEmitter.IsReferenceKind(receiver.Type)
            && PurityJudge.DefinitionOf(receiver.Type) is not StructType { IsReadonly: true } && Owns(receiver, local);
    }

    private static bool Owns(Expression location, LocalVariable? local)
    {
        return Operands.Unwrapped(location) switch
        {
            ThisExpression => local is null,
            LocalReferenceExpression reference => ReferenceEquals(reference.Local, local),
            FieldReferenceExpression field => local is null && !field.Field.Modifiers.IsStatic,
            BackingFieldReferenceExpression field => local is null && !field.Property.Modifiers.IsStatic,
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false } } access => Holds(access.Receiver, local),
            IndexExpression { Indexer: null, Slice: null } index => Holds(index.Receiver, local),
            SwitchExpression or CoalesceExpression => Operands.Selected(location).Any(selected => Owns(selected, local)),
            _ => false,
        };
    }
}