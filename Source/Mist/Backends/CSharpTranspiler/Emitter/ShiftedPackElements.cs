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
    public static void Refuse(object? consumer, DiagnosticBag diagnostics)
    {
        if(Monomorph.InScope() is null || consumer is null or TupleLiteralExpression)
        {
            return;
        }

        var direct = BodyWalker.ChildrenOf(consumer).OfType<Expression>().ToList();
        foreach(var operand in direct.Concat(Entries(consumer)))
        {
            foreach(var (access, path) in Elements(operand, []))
            {
                if(!IsCounted(access) && !direct.Contains(operand))
                {
                    continue;
                }

                if(Shifted(access) is var (pack, held) && !Suits(consumer, operand, access, path, pack, held))
                {
                    using var emission = EmissionDiagnostics.Enter(diagnostics, access.Node);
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
            SwitchExpression choice => choice.Arms.Select(arm => arm.Result),
            NewExpression creation => creation.Initializer.Select(entry => entry.Value),
            _ => [],
        };
    }

    private static bool IsCounted(MemberAccessExpression access)
    {
        return access.Member is FieldResult { TuplePosition: not null };
    }

    private static IEnumerable<(MemberAccessExpression Access, IReadOnlyList<int> Path)> Elements(Expression operand, IReadOnlyList<int> path)
    {
        return operand switch
        {
            MemberAccessExpression access => [(access, path)],
            TupleLiteralExpression literal => literal.Elements.SelectMany((element, index) => Elements(element, [.. path, index])),
            _ => [],
        };
    }

    private static bool Suits(object consumer, Expression operand, MemberAccessExpression access, IReadOnlyList<int> path, TypeParameter pack, IMistType held)
    {
        switch(consumer)
        {
            case SwitchExpression selection when ReferenceEquals(selection.Scrutinee, operand):
                return !IsCounted(access) || selection.Arms.Any(arm => arm is { Pattern: CatchAllPattern, Guard: null });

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
            if(ReferenceEquals(target.Value, operand) || ReferenceEquals(target.Value, access))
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
            case MemberAccessExpression access when Shifted(access) is var (_, held):
                return new LocalReferenceExpression(access.Node, new LocalVariable(access.MemberName, Known(held)));

            case TupleLiteralExpression literal when Elements(literal, []).Any(element => Shifted(element.Access) is not null):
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
        var type = other is MemberAccessExpression access && Shifted(access) is var (_, moved) ? moved : other.Type;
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
}