using System.Runtime.CompilerServices;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// Refuses a use that needs an element to have the type written at its index, in a closing whose pack moves another
/// element there. A use that needs no type from it, such as showing or copying it, is right in every closing.
/// </summary>
internal static class ShiftedPackElements
{
    /// <summary>
    /// A pattern binding inherits the closing's type, including inferred fields of an anonymous object.
    /// Keep its source per local because unrelated literals can share the same interned type.
    /// </summary>
    private static readonly ConditionalWeakTable<LocalVariable, Origin> Bound = [];

    public static void Refuse(object? consumer, DiagnosticBag diagnostics)
    {
        if(Monomorph.InScope() is null || consumer is null or TupleLiteralExpression)
        {
            return;
        }

        var direct = BodyWalker.ChildrenOf(consumer).OfType<Expression>().ToList();
        Note(consumer);
        direct.ForEach(Note);
        foreach(var operand in direct.Concat(Entries(consumer)))
        {
            foreach(var (site, access, path) in Elements(operand, [], consumer))
            {
                if(!IsCounted(access) && !direct.Contains(operand))
                {
                    continue;
                }

                if(Shifted(access) is var (pack, held) && !Suits(consumer, operand, site, access, path, pack, held))
                {
                    using var emission = EmissionDiagnostics.Enter(diagnostics, site.Node);
                    EmissionDiagnostics.RefuseOnce(ProgramModelDiagnostics.PackElementOfUnknownType, new NameValue(access.MemberName), new NameValue(pack.Name));
                }
            }
        }
    }

    /// <summary>
    /// The values a switch or a creation hands to a type through an arm or an initializer entry of its own.
    /// </summary>
    private static IEnumerable<Expression> Entries(object consumer)
    {
        return consumer switch
        {
            SwitchExpression choice => choice.Arms.SelectMany(arm => arm.Guard is { } guard ? [guard, arm.Result] : new[] { arm.Result }),
            NewExpression creation => creation.Initializer.Select(entry => entry.Value),
            _ => [],
        };
    }

    private static bool IsCounted(MemberAccessExpression access)
    {
        return access.Member is FieldResult { TuplePosition: not null };
    }

    /// <summary>
    /// The element reads in an operand. <paramref name="within"/> is the node whose earlier operands can hold the
    /// pattern that binds a name read here, such as <c>A.Item2 is var q &amp;&amp; q</c>.
    /// </summary>
    private static IEnumerable<(Expression Site, MemberAccessExpression Access, IReadOnlyList<int> Path)> Elements(Expression operand, IReadOnlyList<int> path, object? within)
    {
        var source = Projected(operand);
        return source switch
        {
            MemberAccessExpression access => [(operand, access, path)],
            LocalReferenceExpression { Local.IsPatternBound: true } read when Read(read, within) is { } access => [(operand, access, path)],
            TupleLiteralExpression literal => literal.Elements.SelectMany((element, index) => Elements(element, [.. path, index], within)),
            _ => [],
        };
    }

    private static Expression Projected(Expression value)
    {
        if(value is LocalReferenceExpression { Local: { Type: AnonymousType } local })
        {
            if(local.FailureSource is { } initializer)
            {
                return Projected(initializer);
            }

            return Bound.TryGetValue(local, out var origin) ? origin.Value ?? value : value;
        }

        if(value is not MemberAccessExpression { Member: FieldResult field } access
            || access.Receiver.Type is not (TupleType or NamedTupleType or AnonymousType)
            || IsCounted(access))
        {
            return value;
        }

        return Projected(access.Receiver) switch
        {
            TupleLiteralExpression tuple when tuple.Type is TupleType shape && shape.DeclaredIndex(field.Field, tuple.ElementNames) is { } index
                && index < tuple.Elements.Count => Projected(tuple.Elements[index]),
            AnonymousObjectExpression obj when MemberIndex(obj.Type, field) is { } index => Projected(obj.Values[index]),
            _ => value,
        };
    }

    private static int? MemberIndex(IMistType type, LookupResult member)
    {
        if(member is not FieldResult field)
        {
            return null;
        }

        if(type is AnonymousType anonymous)
        {
            for(var index = 0; index < anonymous.Fields.Count; index++)
            {
                if(anonymous.MemberNames[index] == field.Field.Name)
                {
                    return index;
                }
            }

            return null;
        }

        var named = type as NamedTupleType;
        return (named?.Underlying ?? type as TupleType)?.DeclaredIndex(field.Field, named?.ElementNames);
    }

    private static MemberAccessExpression? Read(Expression value, object? within = null)
    {
        value = Projected(value);
        if(value is not LocalReferenceExpression { Local: var local })
        {
            return value as MemberAccessExpression;
        }

        if(!Bound.TryGetValue(local, out var origin) && within is not null)
        {
            foreach(var node in BodyWalker.DescendantsAndSelf(within))
            {
                Note(node);
            }

            _ = Bound.TryAdd(local, new Origin(null));
            _ = Bound.TryGetValue(local, out origin);
        }

        return origin?.Value as MemberAccessExpression;
    }

    /// <summary>
    /// Records the names a pattern gives to a counted position: the scrutinee itself, an element of a tuple written
    /// as the scrutinee, or a position a property pattern names.
    /// </summary>
    private static void Note(object node)
    {
        var (scrutinee, patterns) = node switch
        {
            IsPatternExpression test => (test.Scrutinee, [test.Pattern]),
            SwitchExpression choice => (choice.Scrutinee, choice.Arms.Select(arm => arm.Pattern)),
            _ => default((Expression?, IEnumerable<Pattern>)),
        };

        if(scrutinee is null)
        {
            return;
        }

        foreach(var pattern in patterns)
        {
            Bind(pattern, Projected(scrutinee));
            foreach(var member in BodyWalker.DescendantsAndSelf(pattern).OfType<PropertySubpattern>())
            {
                if(member.Member is not FieldResult { TuplePosition: not null })
                {
                    continue;
                }

                var access = new MemberAccessExpression(member.Node, scrutinee, member.MemberName, member.MemberType, member: member.Member);
                foreach(var capture in Captures(member.Pattern, [], 0))
                {
                    Bound.AddOrUpdate(capture.Local, new Origin(access));
                }
            }
        }
    }

    private static void Bind(Pattern pattern, Expression source)
    {
        var access = Read(source);
        if(source is AnonymousObjectExpression || (access is not null && IsCounted(access)))
        {
            var origin = new Origin(access ?? source);
            foreach(var capture in Captures(pattern, [], 0))
            {
                Bound.AddOrUpdate(capture.Local, origin);
            }
        }

        if(source is not (AnonymousObjectExpression or TupleLiteralExpression))
        {
            return;
        }

        switch(pattern)
        {
            case ConjunctionPattern both:
                foreach(var operand in both.Operands)
                {
                    Bind(operand, source);
                }

                break;

            case TuplePattern tuple when source is TupleLiteralExpression literal:
                foreach(var (element, value) in tuple.Elements.Zip(literal.Elements))
                {
                    Bind(element, Projected(value));
                }

                break;

            case PropertyPattern property:
                foreach(var member in property.Subpatterns)
                {
                    var projection = new MemberAccessExpression(member.Node, source, member.MemberName, member.MemberType, member: member.Member);
                    Bind(member.Pattern, Projected(projection));
                }

                break;
        }
    }

    /// <summary>
    /// The names a pattern binds without testing a type, for the value at <paramref name="path"/> in its scrutinee
    /// (<c>Exact</c>) or for a tuple that holds that value.
    /// </summary>
    private static IEnumerable<(LocalVariable Local, bool Exact)> Captures(Pattern pattern, IReadOnlyList<int> path, int depth)
    {
        if(pattern is { Binding: { } local } and not TypeTestPattern and not PropertyPattern { TypeTest: not null } and not TuplePattern { TestedType: not null })
        {
            yield return (local, depth == path.Count);
        }

        var inner = pattern switch
        {
            PropertyPattern property when depth < path.Count => property.Subpatterns
                .Where(member => MemberIndex(property.NarrowedType, member.Member) == path[depth])
                .SelectMany(member => Captures(member.Pattern, path, depth + 1)),
            ConjunctionPattern both => both.Operands.SelectMany(operand => Captures(operand, path, depth)),
            TuplePattern tuple when depth < path.Count && path[depth] < tuple.Elements.Count => Captures(tuple.Elements[path[depth]], path, depth + 1),
            _ => [],
        };

        foreach(var capture in inner)
        {
            yield return capture;
        }
    }

    private static bool Suits(object consumer, Expression operand, Expression site, MemberAccessExpression access, IReadOnlyList<int> path, TypeParameter pack, IMistType held)
    {
        switch(consumer)
        {
            case SwitchExpression selection when ReferenceEquals(selection.Scrutinee, operand):
                return !IsCounted(access) || (selection.Arms.Any(arm => arm is { Pattern: CatchAllPattern, Guard: null })
                    && selection.Arms.All(arm => Captures(arm.Pattern, path, 0).All(capture => capture.Exact)));

            case SwitchExpression selection when selection.Arms.Any(arm => ReferenceEquals(arm.Guard, operand)):
                return Gives(held, access.Type);

            case IsPatternExpression test when IsCounted(access) && ReferenceEquals(test.Scrutinee, operand):
                return Captures(test.Pattern, path, 0).All(capture => capture.Exact);

            case NewExpression { IsLeftToCSharp: true } left when left.Arguments.Contains(operand):
                return true;

            case InvocationExpression { Method: { } called } call when !(IsCounted(access) && called.TypeParametersList.Count > 0)
                && ChosenByCSharp(called, called.DeclaringType?.MethodsList.Count(method => method.Name == called.Name)):
                return !IsCounted(access) || called.DeclaringType is not { } owner
                    || (Chosen(owner.MethodsList.Where(candidate => candidate.Name == called.Name), call.Arguments, call.WrittenRef, Operands.ReceiverOf(call)?.Type) is { } choice
                        && Answers(choice, called, call.Type));

            case NewExpression { Constructor: { } constructor } creation when creation.Arguments.Contains(operand)
                && ChosenByCSharp(constructor, (constructor.DeclaringType as ConcreteType)?.ConstructorsList.Count):
                return !IsCounted(access) || constructor.DeclaringType is not ConcreteType type
                    || (Chosen(type.ConstructorsList.Where(candidate => !candidate.Modifiers.IsStatic), creation.Arguments, creation.WrittenRef, creation.Type) is { } made
                        && Reaches(made.Selected!, constructor));

            case AssignmentExpression assignment when path.Count == 0 && ReferenceEquals(assignment.Target, operand):
                return assignment.Value is DefaultExpression { Type: SpreadType } || Same(assignment.Value, held);

            case AssignmentExpression { Target: MemberAccessExpression target } when path.Count == 0 && Shifted(target) is var (_, stored):
                return Same(access, stored);

            case ImplicitConversionExpression conversion:
                return Gives(held, At(conversion.TargetType, path));

            case CastExpression { TargetType: not AbstractType } cast:
                return Gives(held, At(cast.TargetType, path));
        }

        foreach(var target in ValueTargets.Of(consumer, new TypeInterner()))
        {
            if(ReferenceEquals(target.Value, operand) || ReferenceEquals(target.Value, site))
            {
                return Gives(held, At(target.To, ReferenceEquals(target.Value, operand) ? path : []))
                    && !(consumer is LocalDeclarationStatement && path.Count == 0 && TypeNameEmitter.Closed(target.To) is SpreadType);
            }
        }

        return path.Count > 0 || pack.ConstraintsList.OfType<TypeConstraint>().Any() || !UsesItsMembers(consumer, operand) || Gives(held, access.Type);
    }

    /// <summary>
    /// The overload that takes every argument of the call once the pack has moved its elements, or null where none does.
    /// </summary>
    private static OverloadChoice<T>? Chosen<T>(IEnumerable<T> overloads, IReadOnlyList<Expression> arguments, IReadOnlyList<bool> writtenRef, IMistType? receiver)
        where T : Method
    {
        var choice = OverloadResolution.Select([.. overloads], [.. arguments.Select(Moved)], receiver as ConstructedType, typeArguments: null, new TypeInterner(),
            writtenRef.Count == arguments.Count ? writtenRef : null, judgesLone: true);
        return choice.Selected is null ? null : choice;
    }

    private static bool Answers(OverloadChoice<Method> choice, Method bound, IMistType result)
    {
        var selected = choice.Selected!;
        return Reaches(selected, bound) && selected.Modifiers.IsRef == bound.Modifiers.IsRef
            && (ConversionRelation.IsIdentity(selected.ReturnType, bound.ReturnType) || ConversionRelation.IsIdentity(choice.Substitution.Apply(selected.ReturnType, new TypeInterner()), result));
    }

    private static bool Reaches(Method selected, Method bound)
    {
        var site = BodyEmitter.ImplicitReceiver ?? FieldReceiver.Emitting;
        var owner = (site is ConstructedType closed ? closed.Definition : site) as MistType;
        return ReferenceEquals(selected, bound) || (selected.Modifiers.IsStatic == bound.Modifiers.IsStatic && selected.DeclaringType is { } declaring
            && MemberAccess.Admits(owner, owner?.Assembly, selected.Modifiers.Accessibility == Accessibility.Protected ? Accessibility.Private : selected.Modifiers.Accessibility, declaring));
    }

    private static Expression Moved(Expression argument)
    {
        switch(argument)
        {
            case var _ when Read(argument) is { } access && Shifted(access) is var (_, held):
                return new LocalReferenceExpression(argument.Node, new LocalVariable(access.MemberName, Known(held)));

            case TupleLiteralExpression literal when Elements(literal, [], null).Any(element => Shifted(element.Access) is not null):
                var elements = literal.Elements.Select(Moved).ToList();
                return new TupleLiteralExpression(literal.Node, elements, literal.ElementNames, new TupleType([.. elements.Select(element => element.Type)]));

            default:
                return argument;
        }
    }

    private static IMistType Known(IMistType held)
    {
        return (held is TypeParameter element ? Monomorph.InScope()?.Declared(element) : null) ?? held;
    }

    private static bool ChosenByCSharp(Method called, int? overloads)
    {
        return called.Modifiers is { IsClrProjected: true } or { IsIntrinsic: true } || overloads > 1;
    }

    private static bool UsesItsMembers(object consumer, Expression operand)
    {
        return consumer switch
        {
            BinaryExpression binary => binary is not { OperatorKind: BinaryOperatorKind.Add, Type: ClassType { Name: nameof(String) } } && binary.Left is not VoidLiteralExpression && binary.Right is not VoidLiteralExpression,
            IfStatement choice => ReferenceEquals(choice.Condition, operand),
            WhileStatement loop => ReferenceEquals(loop.Condition, operand),
            ForStatement loop => ReferenceEquals(loop.Condition, operand),
            ForEachStatement loop => ReferenceEquals(loop.Collection, operand),
            MemberAccessExpression access => access.MemberName is not (nameof(ToString) or nameof(GetHashCode) or nameof(Equals) or nameof(GetType)),
            IndexExpression or UnaryExpression or CompoundAssignmentExpression => true,
            _ => false,
        };
    }

    private static IMistType? At(IMistType target, IReadOnlyList<int> path)
    {
        var type = TypeNameEmitter.Closed(target);
        foreach(var index in path)
        {
            if(BodyEmitter.Unaliased(type) is not TupleType tuple || index >= tuple.ElementTypes.Count)
            {
                return null;
            }

            type = tuple.ElementTypes[index];
        }

        return type;
    }

    private static bool Gives(IMistType held, IMistType? needed)
    {
        return needed switch
        {
            null => true,
            SpreadType => TypeNameEmitter.Expand([needed]) is [var only] && TypeNameEmitter.Emit(only) == TypeNameEmitter.Emit(held),
            TypeParameter => true,
            _ => Assignability.Judge(Known(held), TypeNameEmitter.Closed(needed), new TypeInterner()) is null,
        };
    }

    private static bool Same(Expression other, IMistType held)
    {
        var type = Read(other) is { } access && Shifted(access) is var (_, moved) ? moved : other.Type;
        return TypeNameEmitter.Emit(type) == TypeNameEmitter.Emit(held);
    }

    private static (TypeParameter Pack, IMistType Held)? Shifted(MemberAccessExpression access)
    {
        if(Position(access) is not var (tuple, position)
            || tuple.ElementTypes.Take(position + 1).Select(Open).FirstOrDefault(pack => pack is not null) is not { } moved
            || TypeNameEmitter.TupleSlots(tuple) is not { } slots || slots.Any(slot => slot is SpreadType) || position >= slots.Count)
        {
            return null;
        }

        var written = tuple.ElementTypes[position];
        return written is SpreadType || !(EmittedType.IsRoot(written) || TypeNameEmitter.Emit(written) == TypeNameEmitter.Emit(slots[position]))
            ? (moved, slots[position])
            : null;
    }

    private static (TupleType Held, int Position)? Position(MemberAccessExpression access)
    {
        if(access.Member is FieldResult { TuplePosition: { } counted })
        {
            return counted;
        }

        var (stored, position) = access.Member switch
        {
            FieldResult { Field: { StorageSource: { } field, StorageElementIndex: int index } } => (field.Type, index),
            PropertyResult { Property: { StorageSource: { } property, StorageElementIndex: int index } } => (property.Type, index),
            _ => default,
        };

        if(stored is null && access is { Member: FieldResult positional, Receiver.Type: TupleType tuple })
        {
            return tuple.DeclaredIndex(positional.Field, null) is { } index && access.Type is SpreadType ? (tuple, index) : null;
        }

        return stored is not null && access.Receiver.Type is ConstructedType receiver
            && TypeSubstitution.ForReceiver(receiver).Apply(stored, interner: null) is TupleType held
            && position < held.ElementTypes.Count && !(held.ElementTypes[position] is SpreadType && access.Type is not SpreadType)
                ? (held, position)
                : null;
    }

    private static TypeParameter? Open(IMistType element)
    {
        return element is SpreadType { Operand: TypeParameter { PackLength: null } pack } ? pack : null;
    }

    private sealed record Origin(Expression? Value);
}