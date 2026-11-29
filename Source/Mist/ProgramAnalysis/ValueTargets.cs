using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis;

internal sealed record ValueTarget(Expression? Value, IMistType From, IMistType To, SyntaxNode? At, IReadOnlyList<Expression> About)
{
    public object? Destination { get; init; }

    public Method? Callee { get; init; }

    public bool Converts { get; init; }

    public bool Narrows { get; init; }

    public static ValueTarget Of(Expression value, IMistType to, params Expression[] alsoAbout)
    {
        return new ValueTarget(value, value.Type, to, value.Node, [value, .. alsoAbout]);
    }
}

/// <summary>
/// Every place a value meets a target type. <see cref="Of"/> and <see cref="Declared"/> are the pairs assignability
/// judges; <see cref="Conversions"/> adds the ones only a hand-out judges, where a value reaches a type through a
/// cast, an <c>as</c>, a binding type pattern, a Result payload or a coalescing left side. A pair whose value is null
/// knows only its two types: a loop element, a deconstructed element, a compound result, a pack of arguments.
/// </summary>
internal static class ValueTargets
{
    public static IEnumerable<ValueTarget> Of(object node, TypeInterner interner)
    {
        switch(node)
        {
            case LocalDeclarationStatement { Initializer: ReplaceExpression { IsTake: true } }:
                break;

            case LocalDeclarationStatement { Initializer: { } initializer } local:
                yield return ValueTarget.Of(initializer, local.Local.Type) with { Destination = local.Local };
                break;

            case ReplaceExpression { IsTake: false } replace when ExchangeDecision.NotAnOperand(replace.Slot) is null:
                yield return ValueTarget.Of(replace.Value, replace.Slot.Type, replace.Slot) with { Destination = Written(replace.Slot) };
                break;

            case AssignmentExpression assignment when StorageLocations.NotAssignable(assignment.Target) is null:
                yield return ValueTarget.Of(assignment.Value, StorageLocations.AssignedType(assignment, interner), assignment.Target)
                    with
                { Destination = Written(assignment.Target) };
                break;

            case CompoundAssignmentExpression { ResultType: not ErrorType } compound when StorageLocations.NotAssignable(compound.Target) is null:
                yield return new ValueTarget(null, compound.ResultType, compound.Target.Type, compound.Node, [compound, compound.Target])
                { Destination = Written(compound.Target) };
                break;

            case ReturnStatement { Value: { } value, TargetType: { } target }:
                yield return ValueTarget.Of(value, target);
                break;

            case InvocationExpression call:
                foreach(var pair in Arguments(call.Arguments, call.ParameterTypes, call.Method, call.Node, interner))
                {
                    yield return pair;
                }

                break;

            case NewExpression creation:
                foreach(var pair in Construction(creation, interner))
                {
                    yield return pair;
                }

                break;

            case IndexExpression { ParameterType: { } parameter } index:
                yield return ValueTarget.Of(index.Index, parameter) with { Destination = index.Indexer };
                break;

            case CoalesceExpression coalesce:
                yield return ValueTarget.Of(coalesce.Right, coalesce.Type);
                break;

            case SwitchExpression switchExpression:
                foreach(var arm in switchExpression.Arms)
                {
                    yield return ValueTarget.Of(arm.Result, switchExpression.Type);
                }

                break;

            case ArrayLiteralExpression literal:
                foreach(var element in literal.Elements)
                {
                    yield return ValueTarget.Of(element, literal.ElementType);
                }

                break;

            case LambdaExpression { Result: { } result } lambda when ResultTarget(lambda) is { } target:
                yield return ValueTarget.Of(result, target);
                break;

            case ForEachStatement { ElementConversion: null } loop when EnumerableElement.Of(loop.Collection.Type) is { } element:
                yield return new ValueTarget(null, element, loop.Variable.Type, loop.Collection.Node, [loop.Collection]) { Destination = loop.Variable };
                break;

            case TupleDeconstructionStatement deconstruction:
                foreach(var pair in Deconstruction(deconstruction))
                {
                    yield return pair;
                }

                break;

            case WithBlockStatement ambient when !ReferenceEquals(ambient.KeyType, ambient.Value.Type):
                yield return ValueTarget.Of(ambient.Value, ambient.KeyType);
                break;
        }
    }

    public static IEnumerable<ValueTarget> Declared(MistType type, TypeInterner interner)
    {
        if(type is EnumType { UnderlyingType: { } underlying } enumType)
        {
            foreach(var variant in enumType.MembersList)
            {
                if(variant.Value is { } value)
                {
                    yield return ValueTarget.Of(value, underlying);
                }
            }
        }

        if(type is not MemberType member)
        {
            yield break;
        }

        foreach(var property in member.PropertiesList)
        {
            if(property.Initializer is { } initializer)
            {
                yield return ValueTarget.Of(initializer, property.Type) with { Destination = property };
            }

            if(property.Getter?.ExpressionBody is { } body)
            {
                yield return ValueTarget.Of(body, property.Type);
            }
        }

        foreach(var indexer in member.IndexersList)
        {
            if(indexer.Getter?.ExpressionBody is { } body)
            {
                yield return ValueTarget.Of(body, indexer.Type);
            }
        }

        foreach(var field in (member as ConcreteType)?.FieldsList ?? [])
        {
            if(field.Initializer is { } initializer)
            {
                yield return ValueTarget.Of(initializer, field.Type) with { Destination = field };
            }
        }

        foreach(var pair in Defaults((member as ConcreteType)?.DefaultBlock?.Entries ?? [], member as ConcreteType, interner))
        {
            yield return pair;
        }

        foreach(var constructor in (member as ConcreteType)?.ConstructorsList ?? [])
        {
            foreach(var pair in Arguments(
                constructor.ChainArgumentsList, constructor.ChainParameterTypes, constructor.ChainedConstructor, constructor.DeclarationNode, interner))
            {
                yield return pair;
            }
        }
    }

    private static IEnumerable<ValueTarget> Defaults(IReadOnlyList<DefaultEntry> entries, IMistType? holder, TypeInterner interner)
    {
        var (definition, closing) = holder switch
        {
            ConstructedType { Definition: ConcreteType generic } constructed => (generic, TypeSubstitution.ForReceiver(constructed)),
            ConcreteType concrete => (concrete, TypeSubstitution.Empty),
            _ => (null, TypeSubstitution.Empty),
        };

        foreach(var entry in entries)
        {
            if(definition?.FieldsList.Find(candidate => candidate.Name == entry.FieldName && !candidate.Modifiers.IsStatic) is not { } field)
            {
                continue;
            }

            var type = closing.Apply(field.Type, interner);

            if(entry is DefaultValueEntry valued)
            {
                yield return ValueTarget.Of(valued.Value, type) with { Destination = field };
            }
            else if(entry is DefaultBindingEntry { BoundType: { } bound } binding)
            {
                yield return new ValueTarget(null, bound, type, binding.BindingNode, []) { Destination = field };

                foreach(var pair in Defaults(binding.NestedEntries, bound, interner))
                {
                    yield return pair;
                }
            }
        }
    }

    public static IEnumerable<ValueTarget> Getters(ExtensionBlock block)
    {
        foreach(var property in block.PropertiesList)
        {
            if(property.Getter?.ExpressionBody is { } body)
            {
                yield return ValueTarget.Of(body, property.Type);
            }
        }
    }

    public static IEnumerable<ValueTarget> Conversions(object node)
    {
        switch(node)
        {
            case CastExpression { Operator: null } cast:
                yield return Narrowing(cast.Operand, cast.TargetType, cast) with { Converts = true, Narrows = false };
                break;

            case AsExpression converted:
                yield return Narrowing(converted.Operand, converted.TargetType, converted);
                break;

            case IsPatternExpression test:
                foreach(var target in Patterned(test.Scrutinee, test.Pattern, test))
                {
                    yield return target;
                }

                break;

            case SwitchExpression choice:
                foreach(var target in choice.Arms.SelectMany(arm => Patterned(choice.Scrutinee, arm.Pattern, choice)))
                {
                    yield return target;
                }

                break;

            case ResultConstructionExpression construction:
                var result = ResultTypes.Of(construction.Type);
                yield return ValueTarget.Of(construction.Payload, result is null ? construction.Payload.Type : construction.Case == ResultCase.Success ? result.Success : result.Error);
                break;

            case CoalesceExpression coalesce:
                yield return ValueTarget.Of(coalesce.Left, coalesce.Type);
                break;
        }
    }

    private static ValueTarget Narrowing(Expression operand, IMistType target, Expression about)
    {
        return new ValueTarget(operand, operand.Type, target, operand.Node, [operand, about]) { Narrows = true };
    }

    private static IEnumerable<ValueTarget> Patterned(Expression scrutinee, Pattern pattern, Expression about)
    {
        return Bindings(pattern, scrutinee.Type, nested: false).Select(found => found.Subject is { } subject
            ? new ValueTarget(null, subject, found.Binding.NarrowedType, found.Binding.Node, [about]) { Narrows = true }
            : Narrowing(scrutinee, found.Binding.NarrowedType, about) with { At = found.Binding.Node });
    }

    private static IEnumerable<(Pattern Binding, IMistType? Subject)> Bindings(Pattern pattern, IMistType subject, bool nested)
    {
        IEnumerable<(Pattern, IMistType?)> own = pattern is TypeTestPattern or PropertyPattern or TuplePattern && pattern.Binding is not null
            ? [(pattern, nested ? subject : null)]
            : [];

        return own.Concat(pattern switch
        {
            ConjunctionPattern conjunction => conjunction.Operands.SelectMany(operand => Bindings(operand, subject, nested)),
            TypeTestPattern { Refinement: { } refinement } test => Bindings(refinement, test.NarrowedType, nested: true),
            PropertyPattern property => property.Subpatterns.SelectMany(member => Bindings(member.Pattern, member.MemberType, nested: true)),
            TuplePattern tuple when(Elements(subject) ?? Elements(tuple.NarrowedType)) is { } elements && elements.Count == tuple.Elements.Count
                => tuple.Elements.SelectMany((element, i) => Bindings(element, elements[i], nested: true)),
            ListPattern list => list.Elements.Where(element => element is { Subpattern: not null, ScrutineeType: not null })
                .SelectMany(element => Bindings(element.Subpattern!, element.ScrutineeType!, nested: true)),
            _ => [],
        });
    }

    private static IEnumerable<ValueTarget> Arguments(
        IReadOnlyList<Expression> arguments, IReadOnlyList<IMistType>? parameters, Method? callee, SyntaxNode? call, TypeInterner interner)
    {
        if(parameters is null)
        {
            yield break;
        }

        var passed = arguments.Select(argument => argument is SpreadExpression ? null : argument.Type).ToList();

        if(ArgumentTargets.Unpaired(callee?.ParametersList, parameters, passed, interner) is { } slot)
        {
            var absorbed = arguments.Skip(slot.First).Take(slot.Count).ToList();

            if((absorbed.FirstOrDefault()?.Node ?? call) is { } at)
            {
                yield return new ValueTarget(null, slot.From, slot.To, at, absorbed)
                {
                    Callee = callee,
                    Destination = callee is null ? null : CallArguments.ParameterAt(callee.ParametersList, slot.First),
                };
            }
        }

        if(ArgumentTargets.Of(callee?.ParametersList, parameters, passed, interner) is not { } targets)
        {
            yield break;
        }

        for(var i = 0; i < arguments.Count; i++)
        {
            if(arguments[i] is not SpreadExpression && targets[i] is { } target)
            {
                yield return ValueTarget.Of(arguments[i], target) with
                {
                    Callee = callee,
                    Destination = callee is null ? null : CallArguments.ParameterAt(callee.ParametersList, i),
                };
            }
        }
    }

    private static IEnumerable<ValueTarget> Construction(NewExpression creation, TypeInterner interner)
    {
        foreach(var pair in Arguments(creation.Arguments, creation.ParameterTypes, creation.Constructor, creation.Node, interner))
        {
            yield return pair;
        }

        foreach(var entry in creation.Initializer)
        {
            if(entry.TargetType is { } target)
            {
                yield return ValueTarget.Of(entry.Value, target) with { Destination = Member(entry.Member) };
            }
            else if(entry.Add is { } add)
            {
                foreach(var pair in Arguments([entry.Value], entry.AddParameterTypes, add, entry.Node, interner))
                {
                    yield return pair;
                }
            }
        }
    }

    private static IEnumerable<ValueTarget> Deconstruction(TupleDeconstructionStatement deconstruction)
    {
        if(Elements(deconstruction.Initializer.Type) is not { } elements || elements.Count != deconstruction.Targets.Count)
        {
            yield break;
        }

        for(var i = 0; i < elements.Count; i++)
        {
            if(deconstruction.ElementConversions[i] is null)
            {
                var at = deconstruction.Targets[i].DeclarationNode ?? deconstruction.Initializer.Node;
                yield return new ValueTarget(null, elements[i], deconstruction.Targets[i].Type, at, [deconstruction.Initializer])
                {
                    Destination = deconstruction.Targets[i],
                };
            }
        }
    }

    public static IReadOnlyList<IMistType>? Elements(IMistType type)
    {
        return type switch
        {
            INamedTupleType named => named.Underlying.ElementTypes,
            ITupleType tuple => tuple.ElementTypes,
            _ => null,
        };
    }

    private static IMistType? ResultTarget(LambdaExpression lambda)
    {
        if(lambda.Type is not IFunctionType function)
        {
            return null;
        }

        var declared = lambda.IsAsync ? TaskResult.Of(function.ReturnType) ?? function.ReturnType : function.ReturnType;

        return OptionalUnion.IsVoid(declared) ? null : declared;
    }

    internal static object? Written(Expression target)
    {
        return target switch
        {
            LocalReferenceExpression local => local.Local,
            FieldReferenceExpression field => field.Field,
            PropertyReferenceExpression property => property.Property,
            MemberAccessExpression access => Member(access.Member),
            IndexExpression index => ForeignMembers.IndexerOf(index),
            _ => null,
        };
    }

    private static object? Member(LookupResult? member)
    {
        return member switch
        {
            FieldResult found => found.Field,
            PropertyResult found => found.Property,
            _ => null,
        };
    }
}