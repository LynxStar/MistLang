using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter.Data;

internal abstract class Operand(object? origin, IMistType type)
{
    public object? Origin { get; } = origin;

    public IMistType Type { get; } = type;
}

internal enum ConstantKind
{
    Value,

    SourceText,

    LocalFunction,

    Unit,

    Absent,

    TypeObject,
}

internal sealed class Constant(object? origin, object? value, IMistType type, ConstantKind kind = ConstantKind.Value) : Operand(origin, type)
{
    public object? Value { get; } = value;

    public ConstantKind Kind { get; } = kind;
}

internal sealed class LocalValue(object? origin, LoweredLocal local) : Operand(origin, local.Type)
{
    public LoweredLocal Local { get; } = local;
}

internal abstract class Place(object? origin, IMistType type) : Operand(origin, type)
{
    public abstract LoweredLocal? Root { get; }

    public virtual IAssignmentStorage? Assignment => null;
}

internal sealed class LocalPlace(object? origin, LoweredLocal local) : Place(origin, local.Type)
{
    public LoweredLocal Local { get; } = local;

    public override LoweredLocal? Root => Local;

    public override IAssignmentStorage? Assignment => Local.Assignment;
}

internal sealed class MemberPlace(object? origin, Operand holder, object member, IMistType type) : Place(origin, type)
{
    public bool Storage { get; init; }

    public bool Transfer { get; init; }

    public Operand Holder { get; } = holder;

    public object Member { get; } = member;

    public Field? Field => Member as Field;

    public Property? Property => Member as Property;

    public override LoweredLocal? Root => Holder is Place place ? place.Root : null;

    public override IAssignmentStorage? Assignment { get; } = holder is Place place && member is Field field
        ? place.Assignment?.Project(field) : null;
}

internal sealed record LentPart(int Index);

internal sealed record ContextCell(IMistType Key);

internal sealed class StaticPlace(object? origin, object member, IMistType type, IMistType? holder = null) : Place(origin, type)
{
    public object Member { get; } = member;

    public bool Storage { get; init; }

    public IMistType? Holder { get; } = holder;

    public bool Initializing { get; init; }

    public IReadOnlyList<Operand> Keys { get; init; } = [];

    public Field? Field => Member as Field;

    public Property? Property => Member as Property;

    public override LoweredLocal? Root => null;
}

internal sealed class ElementPlace(object? origin, Operand holder, Operand index, IMistType type) : Place(origin, type)
{
    public Operand Holder { get; } = holder;

    public Operand Index { get; } = index;

    public override LoweredLocal? Root => null;
}