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
    public static void Refuse(object consumer, DiagnosticBag diagnostics)
    {
        if(Monomorph.InScope() is null || consumer is TupleLiteralExpression)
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
            case NewExpression { IsLeftToCSharp: true }:
                return true;

            case InvocationExpression { Method: { } called } call when ChosenByCSharp(called, called.DeclaringType?.MethodsList.Count(method => method.Name == called.Name)):
                return access.Member is not FieldResult { TuplePosition: not null } || called.DeclaringType is not { } owner
                    || AcceptsElement(call.Arguments, operand, path, held, owner.MethodsList.Where(candidate => candidate.Name == called.Name));

            case NewExpression { Constructor: { } constructor } creation when ChosenByCSharp(constructor, (constructor.DeclaringType as ConcreteType)?.ConstructorsList.Count):
                return access.Member is not FieldResult { TuplePosition: not null } || constructor.DeclaringType is not ConcreteType type
                    || AcceptsElement(creation.Arguments, operand, path, held, type.ConstructorsList);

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

    private static bool AcceptsElement(IReadOnlyList<Expression> arguments, Expression operand, IReadOnlyList<int> path, IMistType held, IEnumerable<Method> methods)
    {
        var index = arguments.ToList().IndexOf(operand);
        return index < 0 || methods.Any(method => method.ParametersList.Any(parameter => parameter.IsFlattened)
            || (method.ParametersList.Count >= arguments.Count && method.ParametersList.Skip(arguments.Count).All(parameter => parameter.HasNativeDefault)
                && Gives(held, At(method.ParametersList[index].Type, path))));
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