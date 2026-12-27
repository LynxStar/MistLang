using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed record ValuePath(Expression Root, IReadOnlyList<MemberAccessExpression> Fields);

internal sealed record WrittenPlace(Expression Place, bool IsLost = true);

/// <summary>
/// The storage inside a value that a node writes, and whether it is reached where the value is held by an object closed
/// with <c>unknown</c>. Such an object is read at run time, and the read of a struct or a tuple out of it is a copy, so C#
/// reaches the storage only at a field whose type it can name. Where every field on the way holds <c>unknown</c>, the write
/// would be made to the copy, and the rules that judge locations refuse it. A struct with a dependent parameter may be bound
/// as its own C# struct, which only the emitter knows, so it is not judged here. <see cref="WrittenPlace.IsLost"/> is false
/// where a body that is not seen may write, or where C# passes a whole field itself.
/// </summary>
internal static class UnknownViewPlaces
{
    public static IEnumerable<WrittenPlace> Written(FlowGraphs flowGraphs, object node)
    {
        return node switch
        {
            AssignmentExpression assignment => Target(assignment.Target),
            CompoundAssignmentExpression compound => Target(compound.Target),
            SwapExpression or ReplaceExpression => Exchanges.Written(node).Select(place => new WrittenPlace(place)),
            RefRebindStatement rebind => [new WrittenPlace(rebind.Source)],
            LocalDeclarationStatement { Local.IsRef: true, Initializer: { } aliased } => [new WrittenPlace(aliased)],
            ReturnStatement { IsRef: true, Value: { } returned } => [new WrittenPlace(returned)],
            NewExpression { Constructor: { } constructor } creation => Lent(creation.Arguments, constructor.ParametersList),
            InvocationExpression call => Lent(call.Arguments, call.Parameters ?? []).Concat(Called(flowGraphs, call)),
            _ => Called(flowGraphs, node as Expression),
        };
    }

    public static ValuePath PathOf(Expression place)
    {
        var fields = new List<MemberAccessExpression>();
        var at = Operands.Unwrapped(place);

        while(at is MemberAccessExpression { IsConditional: false, Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var holder } access)
        {
            fields.Insert(0, access);
            at = Operands.Unwrapped(holder);

            if(!OwnedTypes.IsValueHolder(holder.Type))
            {
                break;
            }
        }

        return new ValuePath(at, fields);
    }

    public static string? CopyWritten(Expression place)
    {
        var path = PathOf(place);
        if(path.Root is IndexExpression { Indexer: null, Slice: null } element && StorageLocations.HoldsElements(element.Receiver.Type)
            && Operands.Unwrapped(element.Receiver) is MemberAccessExpression { Member: FieldResult or PropertyResult } held && IsRead(held.Receiver.Type)
            && TypeParameterOccurrences.BearsUnknown(element.Type))
        {
            return Copy(path.Fields.Count, $"an element of '{held.MemberName}'", held);
        }

        return path.Fields is [var first, ..] && IsRead(path.Root.Type) && path.Fields.All(field => TypeParameterOccurrences.BearsUnknown(field.Type))
            ? Copy(path.Fields.Count - 1, $"'{first.MemberName}'", first)
            : null;
    }

    public static string? CopyAssigned(Expression target)
    {
        return Operands.Unwrapped(target) is MemberAccessExpression { IsConditional: false, Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var holder }
            && OwnedTypes.IsValueHolder(holder.Type) && CopyWritten(holder) is not null
                ? CopyWritten(target)
                : null;
    }

    private static string Copy(int fields, string member, MemberAccessExpression read)
    {
        return $"{(fields > 0 ? "a field of " : "")}{UnknownViewReferences.Describe(member, read.Receiver)}";
    }

    private static bool IsRead(IMistType holder)
    {
        return DefaultSlots.ConcreteReceiver(holder) is ConstructedType { Definition: ClassType or StructType { IsRef: false } } view && UnknownViews.IsClosedWithUnknown(view)
            && (view.Definition is ClassType || !((StructType)view.Definition).TypeParametersList.Exists(parameter => parameter.IsDependent));
    }

    private static IEnumerable<WrittenPlace> Target(Expression target)
    {
        yield return new WrittenPlace(target);

        var holder = Operands.Unwrapped(target) switch
        {
            MemberAccessExpression { IsConditional: false, Member: PropertyResult { Property.Modifiers: { IsStatic: false, IsRef: false } } } access => access.Receiver,
            IndexExpression { Indexer.Modifiers.IsRef: false } index => index.Receiver,
            _ => null,
        };

        if(holder is not null && OwnedTypes.IsValueHolder(holder.Type))
        {
            yield return new WrittenPlace(holder);
        }
    }

    private static IEnumerable<WrittenPlace> Lent(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter> parameters)
    {
        return arguments.Where((_, i) => ValuePack.SlotOf(parameters, arguments.Count, i) is var slot && slot < parameters.Count && LendingConvention.PassesLocation(parameters[slot]))
            .Select(argument => new WrittenPlace(argument, IsLost: PathOf(argument).Fields.Count > 1));
    }

    private static IEnumerable<WrittenPlace> Called(FlowGraphs flowGraphs, Expression? expression)
    {
        if(expression is null || UnknownViewReferences.Reached(expression) is not { } reached || !OwnedTypes.IsValueHolder(reached.Receiver.Type)
            || !BodyWalker.DescendantsAndSelf(reached.Receiver).OfType<Expression>().Any(read => HoldsUnknown(read.Type)))
        {
            return [];
        }

        return ValueWrites.By(flowGraphs, reached.Member) ? [new WrittenPlace(reached.Receiver)]
            : ValueBody.Entered(reached.Member) is null && MayChange(reached.Receiver.Type) ? [new WrittenPlace(reached.Receiver, IsLost: false)]
            : [];
    }

    public static bool HoldsUnknown(IMistType type)
    {
        return type switch
        {
            UnknownType or UnknownValueType => true,
            ConstructedType constructed => constructed.TypeArguments.Any(HoldsUnknown) || (constructed.Enclosing is { } enclosing && HoldsUnknown(enclosing)),
            UnionType union => union.Constituents.Any(HoldsUnknown),
            ITupleType tuple => tuple.ElementTypes.Any(HoldsUnknown),
            RefinedType refined => HoldsUnknown(refined.BaseType),
            TypeAlias { AliasedType: { } aliased } => HoldsUnknown(aliased),
            _ => false,
        };
    }

    private static bool MayChange(IMistType type)
    {
        return ((Ancestry.Unwrap(type) as ConstructedType)?.Definition ?? Ancestry.Unwrap(type)) is StructType { IsReadonly: false };
    }
}