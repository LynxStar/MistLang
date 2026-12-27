using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal readonly record struct ReadonlyCall(MistDiagnostic Diagnostic, string Member, string Receiver);

internal readonly record struct HeldReceiver(string Description, bool ByConstraint = false)
{
    public bool Admits(FlowGraphs flowGraphs, object? member)
    {
        return ByConstraint && !ValueWrites.By(flowGraphs, member);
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

    public static ReadonlyCall? MutableCall(FlowGraphs flowGraphs,
        Expression expression, Func<Method, bool> isReadonly, bool includeDirectParameters = false, CloneDerivation? clones = null,
        Func<Expression, string?>? describe = null)
    {
        var (method, receiver) = CallOf(expression);
        var throughMember = method is not null || (receiver is not null && Operands.Unwrapped(receiver) is not LocalReferenceExpression);
        return MutableMember(flowGraphs, receiver, method, method => KeepsReceiver(receiver, method, isReadonly), method?.Name ?? "Invoke", expression, includeDirectParameters && throughMember, clones, describe: describe);
    }

    /// <summary>
    /// A member of a .NET readonly struct cannot change the receiver it is called on (readonly-contexts Requirement 8.1),
    /// nor can one the struct has from <c>System.Object</c>, whose slot an override is called through. That is no promise
    /// about what else it touches, which a readonly scope needs and a CLR member never keeps (purity Requirement 9.2), so
    /// it is answered here for the receiver and not in <see cref="ReadonlyInference"/>. A member that writes through an
    /// argument may be handed the receiver's own storage, so it is not admitted.
    /// </summary>
    private static bool KeepsReceiver(Expression? receiver, Method method, Func<Method, bool> isReadonly)
    {
        return isReadonly(method) || (method.SourceDeclaration ?? method) switch
        {
            var declared when declared.ParametersList.Exists(parameter => parameter.Modifier is { IsRef: true, IsReadonly: false }) => false,
            { Modifiers.IsClrProjected: true, DeclaringType: StructType declaring } => declaring.IsReadonly,
            { Modifiers.IsClrProjected: true, DeclaringType: ClassType } => receiver is not null
                && PurityJudge.DefinitionOf(receiver.Type) is StructType { IsReadonly: true, ClrMetadataName: not null },
            _ => false,
        };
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

    public static ReadonlyCall? MutableGetter(FlowGraphs flowGraphs,
        Expression expression, AccessDirection direction, Func<Property, bool> propertyIsReadonly, Func<Indexer, bool> indexerIsReadonly,
        bool includeDirectParameters = false, CloneDerivation? clones = null, Func<Expression, string?>? describe = null)
    {
        if(direction != AccessDirection.Read)
        {
            return null;
        }

        var receiver = ReadonlyReceiverPath.ReceiverOf(expression);
        if(HeldBy(flowGraphs, receiver, expression, includeDirectParameters, clones, describe: describe) is not { } held)
        {
            return null;
        }

        return expression switch
        {
            MemberAccessExpression { Member: PropertyResult { Property: { Getter: not null } property } } when !propertyIsReadonly(property) && !held.Admits(flowGraphs, property)
                => new ReadonlyCall(ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, property.Name, held.Description),
            ExtensionPropertyAccessExpression { Property: { Getter: not null } property } when !propertyIsReadonly(property) && !held.Admits(flowGraphs, property)
                => new ReadonlyCall(ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, property.Name, held.Description),
            IndexExpression index => ReadIndex(flowGraphs, held, index, propertyIsReadonly, indexerIsReadonly),
            _ => null,
        };
    }

    private static ReadonlyCall? ReadIndex(FlowGraphs flowGraphs,
        HeldReceiver held, IndexExpression index, Func<Property, bool> propertyIsReadonly, Func<Indexer, bool> indexerIsReadonly)
    {
        var count = index.FromEnd?.Count ?? index.Slice?.Count;
        var name = count is not null && !propertyIsReadonly(count) && !held.Admits(flowGraphs, count) ? count.Name
            : index.Indexer is { Getter: not null } indexer && !indexerIsReadonly(indexer) && !held.Admits(flowGraphs, indexer) ? "this[]" : null;
        return name is null ? null : new ReadonlyCall(ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, name, held.Description);
    }

    private static ReadonlyCall? MutableMember<T>(FlowGraphs flowGraphs,
        Expression? receiver, T? member, Func<T, bool> isReadonly, string name, Expression? access = null, bool includeDirectParameters = false,
        CloneDerivation? clones = null, bool includeConstrained = true, Func<Expression, string?>? describe = null)
        where T : class
    {
        if(HeldBy(flowGraphs, receiver, access, includeDirectParameters, clones, includeConstrained, describe) is not { } held || (member is not null && isReadonly(member)) || held.Admits(flowGraphs, member))
        {
            return null;
        }

        return new ReadonlyCall(ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, name, held.Description);
    }

    private static HeldReceiver? HeldBy(FlowGraphs flowGraphs,
        Expression? receiver, Expression? access = null, bool includeDirectParameters = false, CloneDerivation? clones = null, bool includeConstrained = true,
        Func<Expression, string?>? describe = null)
    {
        if(receiver is null || describe is not null)
        {
            return receiver is not null && describe!(receiver) is { } described ? new HeldReceiver(described) : null;
        }

        if(PackedComponents.Root(receiver) is not null)
        {
            return new HeldReceiver("a packed field");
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

        return includeDirectParameters && includeConstrained && ReadonlyConstrainedReceivers.ParameterOf(flowGraphs, receiver) is { } parameter
            ? new HeldReceiver(ReadonlyConstrainedReceivers.Describe(parameter), ByConstraint: true)
            : null;
    }

    private static LocalReferenceExpression? RootOf(Expression? receiver)
    {
        return ReadonlyReceiverPath.PathOf(receiver, IsReadonlyLocal)?.Root;
    }

    public static bool IsReadonlyLocal(LocalVariable local)
    {
        return local is { IsReadonly: true, IsFailed: false, Parameter: null }
            && (!local.IsIterationVariable || OwnedTypes.IsStructStorage(local.Type));
    }
}