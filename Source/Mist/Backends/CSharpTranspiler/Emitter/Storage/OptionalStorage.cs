using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Storage;

internal abstract record OptionalStorage(CsType Type)
{
    public static OptionalStorage Choose(IMistType payload, CsType type, bool addressable = false)
    {
        return Representation.Holds(payload) switch
        {
            Held.ByValue when TypeClasses.Declaration(payload) is StructType { Assembly.HasMistSource: true }
                && !TypeClasses.IsPrimitive(payload) && (addressable || LendingConvention.Located(payload)
                    || payload is ConcreteType { CloneSource: not null } || PackedStorage.IsPacked(payload)) =>
                new Slot(type, new CsNamed("System", "Boolean")),
            Held.ByValue => new NullableValue(new CsConstructed(new CsNamed("System", "Nullable"), [type])),
            Held.ByReference => new Reference(type),
            _ => throw new UnsupportedConstructException($"optional of {payload.Name}"),
        };
    }

    public CsType Signature => this is Reference ? Type.NullableReference() : Type;

    public CsDefault Absent => new(Type);

    public abstract CsExpression Present(CsExpression value);

    public abstract CsExpression HasValue(CsExpression optional);

    public abstract CsExpression Unwrap(CsExpression optional);

    public CsExpression Address(CsExpression optional)
    {
        return this is NullableValue ? throw new UnsupportedConstructException("reference to a nullable payload without writable storage") : Unwrap(optional);
    }

    internal sealed record Slot(CsType Payload, CsNamed Flag) : OptionalStorage(new CsConstructed(new CsNamed("System", "ValueTuple"), [Flag, Payload]))
    {
        public override CsExpression Present(CsExpression value)
        {
            return new CsNew(Type, [new CsLiteral(true, Flag), value]);
        }

        public override CsExpression HasValue(CsExpression optional)
        {
            return new CsMember(optional, "Item1");
        }

        public override CsExpression Unwrap(CsExpression optional)
        {
            return new CsMember(optional, "Item2");
        }
    }

    private sealed record NullableValue(CsType Storage) : OptionalStorage(Storage)
    {
        public override CsExpression Present(CsExpression value)
        {
            return new CsNew(Type, [value]);
        }

        public override CsExpression HasValue(CsExpression optional)
        {
            return new CsMember(optional, "HasValue");
        }

        public override CsExpression Unwrap(CsExpression optional)
        {
            return new CsMember(optional, "Value");
        }
    }

    private sealed record Reference(CsType Storage) : OptionalStorage(Storage)
    {
        public override CsExpression Present(CsExpression value)
        {
            return value;
        }

        public override CsExpression HasValue(CsExpression optional)
        {
            return new CsNotNull(optional);
        }

        public override CsExpression Unwrap(CsExpression optional)
        {
            return optional;
        }
    }
}