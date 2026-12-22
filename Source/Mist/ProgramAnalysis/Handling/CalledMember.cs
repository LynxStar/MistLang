using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Handling;

internal readonly record struct HandedArgument(Expression Value, object? Parameter, string Name, bool IsByWritableReference);

/// <summary>
/// One member a node calls, under the key its signature is recorded by: a method's declaration, or a property's or an
/// indexer's accessor. <see cref="Member"/> is null for a function value, of whose body nothing is known.
/// </summary>
internal sealed record CalledMember(object? Member, string Name, TypeSubstitution Closing, IReadOnlyList<HandedArgument> Arguments)
{
    public Expression? Receiver { get; init; }

    public bool RunsOnInstance { get; init; }

    public MemberType? DeclaringType { get; init; }

    public bool IsForeign { get; init; }

    public bool IsPure { get; init; }

    public bool IsAbstract => RunsOnInstance && !IsForeign && DeclaringType is AbstractType;

    public static IEnumerable<CalledMember> Of(object node, MistType? enclosing, Func<object, AccessDirection> directionOf)
    {
        switch(node)
        {
            case InvocationExpression { Method: null } call:
                yield return new CalledMember(null, "Invoke", TypeSubstitution.Empty, [.. call.Arguments.Select(argument => new HandedArgument(argument, null, "", false))])
                {
                    IsPure = call.Receiver.Type is IFunctionType { IsPure: true },
                };
                break;

            case InvocationExpression { Method: { } method } call:
                yield return Calling(node, method, call.Arguments, enclosing) with
                {
                    Receiver = Operands.ReceiverOf(call),
                    RunsOnInstance = !method.Modifiers.IsStatic && (method.DeclaringType is not null || method.DeclaringBlock is not null),
                };
                break;

            case NewExpression { Constructor: { } constructor } creation:
                yield return Calling(node, constructor, creation.Arguments, enclosing);
                break;

            case ObjectInitializerAssignment { IsTargetFailed: false, Add: { } add } entry:
                yield return Calling(node, add, [entry.Value], enclosing);
                break;

            case BinaryExpression { Operator: { Modifiers.IsIntrinsic: false } called } binary:
                yield return Calling(node, called, [binary.Left, binary.Right], enclosing);
                break;

            case UnaryExpression { Operator: { Modifiers.IsIntrinsic: false } called } unary:
                yield return Calling(node, called, [unary.Operand], enclosing);
                break;

            case CompoundAssignmentExpression { Operator: { Modifiers.IsIntrinsic: false } called } compound:
                yield return Calling(node, called, [compound.Target, compound.Value], enclosing);
                break;

            case CastExpression { Operator: { Modifiers.IsIntrinsic: false } called } cast:
                yield return Calling(node, called, [cast.Operand], enclosing);
                break;

            case ImplicitConversionExpression { Operator: { Modifiers.IsIntrinsic: false } called } conversion:
                yield return Calling(node, called, [conversion.Operand], enclosing);
                break;

            case PropertyReferenceExpression { Property: { Getter: { } getter } property } when directionOf(node).HasFlag(AccessDirection.Read):
                yield return Getting(node, property, getter, null, enclosing);
                break;

            case MemberAccessExpression { Member: PropertyResult { Property: { Getter: { } getter } property } } access when directionOf(node).HasFlag(AccessDirection.Read):
                yield return Getting(node, property, getter, access.Receiver, enclosing);
                break;

            case ExtensionPropertyAccessExpression { Property: { Getter: { } getter } property } extension when directionOf(node).HasFlag(AccessDirection.Read):
                yield return Getting(node, property, getter, extension.Receiver, enclosing) with { Closing = extension.BlockClosing ?? TypeSubstitution.Empty };
                break;

            case IndexExpression { Indexer: { Getter: { } getter } indexer } index when directionOf(node).HasFlag(AccessDirection.Read):
                yield return new CalledMember(getter, "this[]", ClosingOf(node, enclosing), [Indexing(index, indexer)])
                {
                    Receiver = index.Receiver,
                    RunsOnInstance = true,
                    DeclaringType = indexer.DeclaringType,
                    IsForeign = ForeignMembers.Is(indexer),
                };
                break;
        }
    }

    public static IEnumerable<CalledMember> ClosedAt(object node, MistType? enclosing)
    {
        if(node is FunctionReferenceExpression { Method: var method, TypeArguments: var arguments, Receiver: var receiver })
        {
            var declared = method.SourceDeclaration ?? method;

            return [Declared(method, method.BlockClosing.Extend(TypeSubstitution.ForReceiver((receiver?.Type ?? enclosing) as ConstructedType))
                .Extend(TypeSubstitution.ForParameters(declared.TypeParametersList, arguments)), [])];
        }

        return Of(node, enclosing, static _ => AccessDirection.Read);
    }

    public static CalledMember? Setting(Expression target, Expression value, MistType? enclosing)
    {
        if(StorageLocations.ReturnedReference(target) is not null)
        {
            return null;
        }

        var (receiver, property, indexer) = target switch
        {
            PropertyReferenceExpression set => (null, set.Property, null),
            MemberAccessExpression { Member: PropertyResult found } access => (access.Receiver, found.Property, null),
            ExtensionPropertyAccessExpression extension => (extension.Receiver, extension.Property, null),
            IndexExpression { Indexer: { } indexed } index => (index.Receiver, null, indexed),
            _ => default((Expression?, Property?, Indexer?)),
        };

        var setter = property?.Setter ?? indexer?.Setter;

        if(setter is null)
        {
            return null;
        }

        var stored = new HandedArgument(value, setter.ValueParameter, "value", false);

        return new CalledMember(setter, property?.Name ?? "this[]", ClosingOf(target, enclosing), target is IndexExpression at ? [Indexing(at, indexer!), stored] : [stored])
        {
            Receiver = receiver,
            RunsOnInstance = property is null or { Modifiers.IsStatic: false },
            DeclaringType = property?.DeclaringType ?? indexer?.DeclaringType,
            IsForeign = ForeignMembers.Is((object?)property ?? indexer),
        };
    }

    public static CalledMember? Chaining(object root, object? member)
    {
        return member is Constructor { ChainedConstructor: { } chained } constructor && root is Expression argument && constructor.ChainArgumentsList.IndexOf(argument) is >= 0 and var position
            ? Declared(chained, TypeSubstitution.ForReceiver((constructor.DeclaringType as ConcreteType)?.BaseType as ConstructedType),
                [.. constructor.ChainArgumentsList.Select((value, index) => (value, index)).Where(each => each.index == position)
                    .Select(each => Handed(chained, constructor.ChainArgumentsList.Count, each.index, each.value))])
            : null;
    }

    private static CalledMember Calling(object node, Method method, IReadOnlyList<Expression> arguments, MistType? enclosing)
    {
        return Declared(method, ClosingOf(node, enclosing), [.. arguments.Select((value, index) => Handed(method, arguments.Count, index, value))]);
    }

    private static CalledMember Declared(Method method, TypeSubstitution closing, IReadOnlyList<HandedArgument> arguments)
    {
        var declared = method.SourceDeclaration ?? method;

        return new CalledMember(declared, declared is Constructor { DeclaringType: { } built } ? $"new {built.Name}" : declared.Name, closing, arguments)
        {
            DeclaringType = declared.DeclaringType,
            IsForeign = ForeignMembers.Is(method),
            IsPure = method.Modifiers.IsPure,
        };
    }

    private static HandedArgument Handed(Method method, int count, int index, Expression value)
    {
        var declared = (method.SourceDeclaration ?? method).ParametersList;
        var slot = Math.Min(ValuePack.SlotOf(method.ParametersList, count, index), declared.Count - 1);

        return slot < 0
            ? new HandedArgument(value, null, "", false)
            : new HandedArgument(value, declared[slot], declared[slot].Name, Rules.PositionDecision.WritableArgument(declared[slot].Modifier) is not null);
    }

    private static HandedArgument Indexing(IndexExpression index, Indexer indexer)
    {
        return new HandedArgument(index.Index, indexer.ParametersList.FirstOrDefault(), indexer.ParametersList.FirstOrDefault()?.Name ?? "", false);
    }

    private static CalledMember Getting(object node, Property property, PropertyAccessor getter, Expression? receiver, MistType? enclosing)
    {
        return new CalledMember(getter, property.Name, ClosingOf(node, enclosing), [])
        {
            Receiver = receiver,
            RunsOnInstance = !property.Modifiers.IsStatic,
            DeclaringType = property.DeclaringType,
            IsForeign = ForeignMembers.Is(property),
        };
    }

    private static TypeSubstitution ClosingOf(object node, MistType? enclosing)
    {
        return FormattingCallbacks.Uses(node, enclosing).Select(use => use.Closing).FirstOrDefault() ?? TypeSubstitution.Empty;
    }
}