using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding.StorageWrites;

internal enum StorageNodeKind : byte
{
    Other,
    MemberAccess,
    Invocation,
    FieldReference,
    BackingFieldReference,
    PropertyReference,
    ExtensionProperty,
    Index,
    TypeReference,
    Assignment,
    CompoundAssignment,
    Spread,
    Creation,
    Default,
    Binary,
    Unary,
    ImplicitConversion,
    Cast,
    ForEach
}

internal interface IStorageNodes
{
    IEqualityComparer<IFailureValue> ValueIdentity { get; }

    StorageNodeKind Kind(object node);
    IFailureValue Target(IFailureValue assignment);
    IFailureValue Value(IFailureValue assignment);
    bool IsCoalescing(IFailureValue assignment);
    IMethod? Applied(IFailureValue operation);
    IFailureValue Left(IFailureValue binary);
    IFailureValue Right(IFailureValue binary);
    IFailureValue Operand(IFailureValue operation);
    IMistType TargetType(IFailureValue conversion);
    IFailureValue Receiver(IFailureValue access);
    LookupResult? Member(IFailureValue access);
    bool IsConditional(IFailureValue access);
    IMistType ReferencedType(IFailureValue reference);
    IProperty Property(IFailureValue access);
    IReadOnlyList<IConstructedType> Path(IFailureValue reference);
    IIndexer? Indexer(IFailureValue access);
    IReadOnlyList<IFailureValue> Arguments(IFailureValue access);
}

internal interface IStorageRoutines
{
    void Call(IFailureValue invocation);
    void Construction(IFailureValue creation);
    void DefaultOf(IMistType defaulted);
    void Operator(IMethod applied, IReadOnlyList<IMistType> operands);
    void Enumeration(object loop);
}

internal sealed class StorageCollection(StorageAccesses accesses, IStorageNodes nodes, IStorageRoutines routines, IStorageEffect effect)
{
    private readonly HashSet<IFailureValue> written = new(nodes.ValueIdentity);
    private readonly HashSet<IFailureValue> alsoRead = new(nodes.ValueIdentity);

    public void Visit(object node)
    {
        var kind = nodes.Kind(node);
        if(kind == StorageNodeKind.Other)
        {
            return;
        }

        if(kind == StorageNodeKind.ForEach)
        {
            routines.Enumeration(node);
        }
        else if(node is IFailureValue value)
        {
            if(IsAccess(kind))
            {
                if(Reads(value))
                {
                    Access(kind, value, false, accesses.NoTypes);
                }
            }
            else
            {
                Operation(kind, value);
            }
        }
    }

    private static bool IsAccess(StorageNodeKind kind)
    {
        return kind is StorageNodeKind.MemberAccess or StorageNodeKind.PropertyReference
            or StorageNodeKind.Index or StorageNodeKind.ExtensionProperty;
    }

    private bool Reads(IFailureValue access)
    {
        return !written.Contains(access) || alsoRead.Contains(access);
    }

    private void Operation(StorageNodeKind kind, IFailureValue value)
    {
        if(kind == StorageNodeKind.Invocation)
        {
            routines.Call(value);
        }
        else if(kind == StorageNodeKind.Assignment)
        {
            Assign(value);
        }
        else if(kind == StorageNodeKind.CompoundAssignment)
        {
            Update(value);
        }
        else if(kind == StorageNodeKind.Creation)
        {
            routines.Construction(value);
        }
        else if(kind == StorageNodeKind.Default)
        {
            routines.DefaultOf(value.Type);
        }
        else if(nodes.Applied(value) is IMethod applied)
        {
            routines.Operator(applied, Operands(kind, value));
        }
    }

    private void Assign(IFailureValue assignment)
    {
        var target = nodes.Target(assignment);
        _ = written.Add(target);
        if(nodes.IsCoalescing(assignment))
        {
            _ = alsoRead.Add(target);
        }

        Write(target, nodes.Value(assignment).Type);
    }

    private void Update(IFailureValue compound)
    {
        var target = nodes.Target(compound);
        _ = written.Add(target);
        _ = alsoRead.Add(target);
        Write(target, target.Type);
        if(nodes.Applied(compound) is IMethod applied)
        {
            routines.Operator(applied, Types(target.Type, nodes.Value(compound).Type));
        }
    }

    private IReadOnlyList<IMistType> Operands(StorageNodeKind kind, IFailureValue operation)
    {
        if(kind == StorageNodeKind.Binary)
        {
            return Types(nodes.Left(operation).Type, nodes.Right(operation).Type);
        }

        if(kind == StorageNodeKind.Unary)
        {
            return Types(nodes.Operand(operation).Type, null);
        }

        return Types(nodes.Operand(operation).Type, nodes.TargetType(operation));
    }

    private static IReadOnlyList<IMistType> Types(IMistType first, IMistType? second)
    {
        return second is null ? [first] : [first, second];
    }

    private void Write(IFailureValue target, IMistType stored)
    {
        var kind = nodes.Kind(target);
        if(kind == StorageNodeKind.Spread)
        {
            Write(nodes.Operand(target), stored);
        }
        else if(IsDirect(kind, target))
        {
            effect.Mention(target.Type);
        }
        else if(IsAccess(kind))
        {
            Access(kind, target, true, Types(stored, null));
        }
    }

    private bool IsDirect(StorageNodeKind kind, IFailureValue target)
    {
        return kind == StorageNodeKind.FieldReference || kind == StorageNodeKind.BackingFieldReference
            || (kind == StorageNodeKind.MemberAccess && nodes.Member(target) is FieldResult)
            || (kind == StorageNodeKind.Index && nodes.Indexer(target) is null);
    }

    private void Access(StorageNodeKind kind, IFailureValue access, bool isStore, IReadOnlyList<IMistType> stored)
    {
        if(kind == StorageNodeKind.MemberAccess)
        {
            if(nodes.Member(access) is PropertyResult found)
            {
                accesses.Accessor(found.Declared, isStore, accesses.ReceiverConstructed(access), found.Path, stored, effect);
            }
        }
        else if(kind == StorageNodeKind.PropertyReference)
        {
            accesses.Accessor(nodes.Property(access), isStore, null, nodes.Path(access), stored, effect);
        }
        else if(kind == StorageNodeKind.ExtensionProperty)
        {
            accesses.ExtensionAccessor(nodes.Property(access), isStore, nodes.Receiver(access).Type, stored, effect);
        }
        else if(nodes.Indexer(access) is IIndexer indexer)
        {
            accesses.Member(indexer, isStore, nodes.Receiver(access).Type, Passed(access, stored), effect);
        }
    }

    private List<IMistType> Passed(IFailureValue access, IReadOnlyList<IMistType> stored)
    {
        var arguments = nodes.Arguments(access);
        var types = new List<IMistType>(arguments.Count + stored.Count);
        for(var index = 0; index < arguments.Count; index++)
        {
            types.Add(arguments[index].Type);
        }

        types.AddRange(stored);
        return types;
    }
}