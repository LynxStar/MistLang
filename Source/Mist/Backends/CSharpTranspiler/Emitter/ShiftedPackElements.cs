using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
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
        if(Monomorph.InScope() is null || consumer is null)
        {
            return;
        }

        RefuseCounted(consumer, diagnostics, consumer is Statement and not Block);
        if(consumer is TupleLiteralExpression)
        {
            return;
        }

        foreach(var operand in BodyWalker.ChildrenOf(consumer).OfType<Expression>())
        {
            foreach(var (access, path) in Elements(operand, []))
            {
                if(Shifted(access) is var (pack, held) && !Suits(consumer, operand, access, path, pack, held))
                {
                    using var emission = EmissionDiagnostics.Enter(diagnostics, access.Node);
                    EmissionDiagnostics.RefuseOnce(ProgramModelDiagnostics.PackElementOfUnknownType, new NameValue(access.MemberName), new NameValue(pack.Name));
                }
            }
        }
    }

    /// <summary>
    /// A position counted through a pack of unknown length names another element once the pack moves it. Only the two
    /// uses <see cref="Takes"/> lists are right for whatever element is there, so every other parent refuses the read.
    /// A property pattern that names the position is refused as well. A statement is walked whole, up to the blocks
    /// whose statements are emitted one by one, so a read is judged even where its parent is not emitted on its own.
    /// </summary>
    private static void RefuseCounted(object consumer, DiagnosticBag diagnostics, bool whole)
    {
        foreach(var child in BodyWalker.ChildrenOf(consumer))
        {
            var (member, name, node) = child switch
            {
                MemberAccessExpression read => (read.Member, read.MemberName, read.Node),
                PropertySubpattern named => (named.Member, named.MemberName, named.Node),
                _ => default,
            };

            if(member is FieldResult { TuplePosition: var (shape, index) } && Moved(shape, index) is var (pack, held)
                && !(child is MemberAccessExpression taken && Takes(consumer, taken, held)))
            {
                using var emission = EmissionDiagnostics.Enter(diagnostics, node);
                EmissionDiagnostics.RefuseOnce(ProgramModelDiagnostics.PackElementOfUnknownType, new NameValue(name), new NameValue(pack.Name));
            }

            if(whole ? child is not Block : child is not (Expression or Statement))
            {
                RefuseCounted(child, diagnostics, whole);
            }
        }
    }

    private static (TypeParameter Pack, IMistType Held)? Moved(TupleType shape, int index)
    {
        return shape.ElementTypes.Take(index).Select(Open).FirstOrDefault(pack => pack is not null) is { } pack
            && TypeNameEmitter.TupleSlots(shape) is { } slots && !slots.Any(slot => slot is SpreadType) && index < slots.Count
            && TypeNameEmitter.Emit(shape.ElementTypes[index]) != TypeNameEmitter.Emit(slots[index])
                ? (pack, slots[index])
                : null;
    }

    /// <summary>
    /// A hole of an interpolated string shows any element. A typed local, a return, a field or a variable, and a
    /// parameter of the one method or constructor Mist declares under that name, take it where their type does.
    /// </summary>
    private static bool Takes(object consumer, MemberAccessExpression read, IMistType held)
    {
        var handed = consumer switch
        {
            InterpolatedStringHole => true,
            LocalDeclarationStatement or ReturnStatement { IsRef: false } => true,
            AssignmentExpression { Target: LocalReferenceExpression or FieldReferenceExpression } => true,
            AssignmentExpression { Target: MemberAccessExpression { Member: FieldResult { TuplePosition: null } } target } => Shifted(target) is null,
            InvocationExpression { Method: { TypeParametersList.Count: 0, DeclaringType: { } owner } called } call =>
                IsDeclaredAlone(called, owner.MethodsList.Count(method => method.Name == called.Name))
                    && ReferenceEquals(Definition(Operands.ReceiverOf(call)?.Type ?? BodyEmitter.ImplicitReceiver), owner),
            NewExpression { IsLeftToCSharp: false, Constructor: { DeclaringType: ConcreteType made } constructor } =>
                IsDeclaredAlone(constructor, made.ConstructorsList.Count(candidate => !candidate.Modifiers.IsStatic)),
            _ => false,
        };

        return handed && (consumer is InterpolatedStringHole
            || (ValueTargets.Of(consumer, new TypeInterner()).FirstOrDefault(target => ReferenceEquals(target.Value, read)) is { RequiresIdentity: false, To: var to }
                && TypeNameEmitter.Closed(to) is not (SpreadType or TypeParameter) && Gives(held, to)));
    }

    private static bool IsDeclaredAlone(Method called, int overloads)
    {
        return overloads == 1 && !ChosenByCSharp(called, overloads) && !called.ParametersList.Any(parameter => parameter.IsFlattened);
    }

    private static IMistType? Definition(IMistType? type)
    {
        return type is ConstructedType closed ? closed.Definition : type;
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
            case SwitchExpression:
            case InvocationExpression { Method: { } called } when ChosenByCSharp(called, called.DeclaringType?.MethodsList.Count(method => method.Name == called.Name)):
            case NewExpression { IsLeftToCSharp: true }:
            case NewExpression { Constructor: { } constructor } when ChosenByCSharp(constructor, (constructor.DeclaringType as ConcreteType)?.ConstructorsList.Count):
                return true;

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
            _ => Assignability.Judge((held is TypeParameter element ? Monomorph.InScope()?.Declared(element) : null) ?? held, TypeNameEmitter.Closed(needed), new TypeInterner()) is null,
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