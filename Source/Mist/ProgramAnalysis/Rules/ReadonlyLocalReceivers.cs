using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis.Rules;

internal readonly record struct ReadonlyCall(MistDiagnostic Diagnostic, string Member, string Receiver);

internal readonly record struct HeldReceiver(string Description, bool ByConstraint = false)
{
    public bool Admits(object? member)
    {
        return ByConstraint && !ValueWrites.By(member);
    }
}

internal static partial class ReadonlyLocalReceivers
{
    public static ReadonlyHit? WriteOf(Expression expression)
    {
        return expression switch
        {
            AssignmentExpression assignment => WriteThrough(assignment.Target),
            CompoundAssignmentExpression compound => WriteThrough(compound.Target),
            _ => null,
        };
    }

    public static ReadonlyHit? WriteThrough(Expression target)
    {
        var location = Operands.Unwrapped(target);
        var receiver = location is InvocationExpression call && call.Signature?.Modifiers.IsRef != true ? null : ReadonlyReceiverPath.ReceiverOf(location);

        return RootOf(receiver) is { } root
            ? new ReadonlyHit(ProgramAnalysisDiagnostics.ReadonlyVariableReassigned, target, root.Local.Name, "local variable")
            : null;
    }

    public static ReadonlyCall? MutableCall(
        Expression expression, Func<Method, bool> isReadonly, bool includeDirectParameters = false, CloneDerivation? clones = null)
    {
        var (method, receiver) = CallOf(expression);
        var throughMember = method is not null || (receiver is not null && Operands.Unwrapped(receiver) is not LocalReferenceExpression);
        return MutableMember(receiver, method, isReadonly, method?.Name ?? "Invoke", expression, includeDirectParameters && throughMember, clones);
    }

    private static (Method? Method, Expression? Receiver) CallOf(Expression expression)
    {
        return expression switch
        {
            InvocationExpression { Method: null, Receiver.Type: IFunctionType { IsPure: true } } => (null, null),
            InvocationExpression call => (call.Signature, ReadonlyReceiverPath.InstanceOf(call)),
            IndexExpression { Slice.Method: { } slice } index => (slice, index.Receiver),
            _ => (null, null),
        };
    }

    public static ReadonlyCall? MutableGetter(
        Expression expression, AccessDirection direction, Func<Property, bool> propertyIsReadonly, Func<Indexer, bool> indexerIsReadonly,
        bool includeDirectParameters = false, CloneDerivation? clones = null)
    {
        if(direction != AccessDirection.Read)
        {
            return null;
        }

        var receiver = ReadonlyReceiverPath.ReceiverOf(expression);
        if(HeldBy(receiver, expression, includeDirectParameters, clones) is not { } held)
        {
            return null;
        }

        return expression switch
        {
            MemberAccessExpression { Member: PropertyResult { Property: { Getter: not null } property } } when !propertyIsReadonly(property) && !held.Admits(property)
                => new ReadonlyCall(ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, property.Name, held.Description),
            ExtensionPropertyAccessExpression { Property: { Getter: not null } property } when !propertyIsReadonly(property) && !held.Admits(property)
                => new ReadonlyCall(ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, property.Name, held.Description),
            IndexExpression index => ReadIndex(held, index, propertyIsReadonly, indexerIsReadonly),
            _ => null,
        };
    }

    private static ReadonlyCall? ReadIndex(
        HeldReceiver held, IndexExpression index, Func<Property, bool> propertyIsReadonly, Func<Indexer, bool> indexerIsReadonly)
    {
        var count = index.FromEnd?.Count ?? index.Slice?.Count;
        var name = count is not null && !propertyIsReadonly(count) && !held.Admits(count) ? count.Name
            : index.Indexer is { Getter: not null } indexer && !indexerIsReadonly(indexer) && !held.Admits(indexer) ? "this[]" : null;
        return name is null ? null : new ReadonlyCall(ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, name, held.Description);
    }

    private static ReadonlyCall? MutableMember<T>(
        Expression? receiver, T? member, Func<T, bool> isReadonly, string name, Expression? access = null, bool includeDirectParameters = false,
        CloneDerivation? clones = null, bool includeConstrained = true)
        where T : class
    {
        if(HeldBy(receiver, access, includeDirectParameters, clones, includeConstrained) is not { } held || (member is not null && isReadonly(member)) || held.Admits(member))
        {
            return null;
        }

        return new ReadonlyCall(ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, name, held.Description);
    }

    private static HeldReceiver? HeldBy(
        Expression? receiver, Expression? access = null, bool includeDirectParameters = false, CloneDerivation? clones = null, bool includeConstrained = true)
    {
        if(receiver is null)
        {
            return null;
        }

        if(RootOf(receiver) is { } root)
        {
            return new HeldReceiver(ReadonlyReceiverPath.Describe(receiver, root, "local variable"));
        }

        if(ReadonlyParameterReceivers.PathOf(receiver) is { } path)
        {
            var leased = clones is not null && ReadonlyParameterReceivers.LeftToReferenceRules(path.Root.Local, clones);
            if(path.CrossesViewOrCall || (access is not null && ReadonlyReceiverPath.IsView(access)) || (includeDirectParameters && !leased))
            {
                return new HeldReceiver(ReadonlyParameterReceivers.Describe(receiver, path.Root));
            }

            includeConstrained &= !leased;
        }

        return includeDirectParameters && includeConstrained && ReadonlyConstrainedReceivers.ParameterOf(receiver) is { } parameter
            ? new HeldReceiver(ReadonlyConstrainedReceivers.Describe(parameter), ByConstraint: true)
            : null;
    }

    private static LocalReferenceExpression? RootOf(Expression? receiver)
    {
        return ReadonlyReceiverPath.PathOf(receiver, IsReadonlyLocal)?.Root;
    }

    private static bool IsReadonlyLocal(LocalVariable local)
    {
        return local is { IsReadonly: true, IsFailed: false, Parameter: null }
            && (!local.IsIterationVariable || OwnedTypes.IsStructStorage(local.Type));
    }
}