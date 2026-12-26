using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal readonly record struct MemberUse(Expression? Receiver, object Member);

/// <summary>
/// Which members a node runs and on what value, and whether running a member can change the struct it runs on: the one a
/// getter runs on, or the one a local holds. The member answers, whichever syntax reaches it: a call, a property or element
/// read, a clone or a pattern. <see cref="ReadonlyInference"/> answers a wider question, because it also refuses a write to
/// storage the struct only refers to. A member whose body is not known counts as writing, and so does a use no rule here
/// follows. <see cref="Keeps"/> is the second judgement of a member, from what the flow pass proved of it: there a member
/// that proved nothing counts as writing, and one whose proof says it leaves <c>this</c> alone does not, body or no body.
/// </summary>
internal static class ReceiverWrites
{
    public static IEnumerable<MemberUse> Uses(object node)
    {
        return node switch
        {
            InvocationExpression { Method: { } method } call when Runs(Operands.ReceiverOf(call), IsInstance(method)) => [new(Operands.ReceiverOf(call), method)],
            FunctionReferenceExpression { Method: var method } function when Runs(function.Receiver, IsInstance(method)) => [new(function.Receiver, method)],
            PropertyReferenceExpression { Property: var property } when !property.Modifiers.IsStatic => [new(null, property)],
            MemberAccessExpression { Member: PropertyResult { Property: var property } } access => [new(access.Receiver, property)],
            ExtensionPropertyAccessExpression access => [new(access.Receiver, access.Property)],
            IndexExpression index => Members(index).Select(member => new MemberUse(index.Receiver, member)),
            CloneExpression clone when PurityJudge.CloneOf(clone.Type) is { } method => [new(clone.Source, method)],
            IsPatternExpression test => Tested([test.Pattern]).Select(member => new MemberUse(test.Scrutinee, member)),
            SwitchExpression choice => Tested(choice.Arms.Select(arm => arm.Pattern)).Select(member => new MemberUse(choice.Scrutinee, member)),
            _ => [],
        };
    }

    public static IEnumerable<Expression> Of(object node)
    {
        return Uses(node).Where(use => use.Receiver is not (null or TypeReferenceExpression) && IsChangeable(use.Receiver.Type) && By(use.Member))
            .Select(use => use.Receiver!);
    }

    public static bool By(object member)
    {
        var filled = member switch
        {
            Property { DeclaringType: AbstractType } property => ReadonlyInference.Declared(property.Getter, property.Modifiers),
            Indexer { DeclaringType: AbstractType } indexer => ReadonlyInference.Declared(indexer.Getter, indexer.Modifiers),
            _ => null as MemberModifiers?,
        };
        return filled is { IsReadonly: false, IsPure: false } || Reached(new Stack<object>([member]));
    }

    public static bool Keeps(object member, Signatures known)
    {
        var (signature, modifiers, declaring) = (member is Method { SourceDeclaration: { } source } ? source : member) switch
        {
            Method method => (known.Of(method), method.Modifiers, method.DeclaringType),
            Property property => (known.OfGetter(property), property.Modifiers, property.DeclaringType),
            Indexer indexer => (known.OfGetter(indexer), indexer.Modifiers, indexer.DeclaringType),
            _ => (MemberSignature.Nothing, default, null),
        };
        return signature.Readonly || signature.Level is ThisTier.ReadonlyRef or ThisTier.Frozen
            || modifiers.IsReadonly || declaring is { Modifiers.IsReadonly: true };
    }

    public static bool To(LocalVariable local, IEnumerable<object> code)
    {
        var members = new Stack<object>();
        return code.Any(root => Changes(root, local, members)) || Reached(members);
    }

    private static IEnumerable<object> Members(IndexExpression index)
    {
        return new object?[] { index.Indexer, index.FromEnd?.Count, index.Slice?.Count, index.Slice?.Indexer, index.Slice?.Method }.OfType<object>();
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
                || UnseenWrites.Stores(node).Any(store => Stores(store.Target, local)) || Lends(node, local))
            {
                return true;
            }

            foreach(var use in Uses(node))
            {
                if(use.Receiver is null ? local is null : Holds(use.Receiver, local))
                {
                    members.Push(use.Member);
                }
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

    private static bool Runs(Expression? receiver, bool instance)
    {
        return receiver is not null || instance;
    }

    private static bool Holds(Expression? receiver, LocalVariable? local)
    {
        return receiver is not null && IsChangeable(receiver.Type) && Owns(receiver, local);
    }

    private static bool IsChangeable(IMistType type)
    {
        return !IsShared(type) && PurityJudge.DefinitionOf(type) is not StructType { IsReadonly: true };
    }

    private static bool IsShared(IMistType type)
    {
        return type switch
        {
            IQualifiedType qualified => IsShared(qualified.ReferentType),
            ClassType or AbstractType or FunctionType or UnknownType => true,
            RefinedType refined => IsShared(refined.BaseType),
            TypeAlias { AliasedType: { } aliased } => IsShared(aliased),
            ConstructedType constructed => IsShared(constructed.Definition),
            TypeParameter parameter => parameter.ConstraintsList.Exists(constraint => constraint.Kind == TypeParameterConstraintKind.Class),
            _ => false,
        };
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