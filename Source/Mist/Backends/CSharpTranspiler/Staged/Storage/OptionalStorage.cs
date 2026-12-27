using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Storage;

internal abstract record OptionalStorage(CsType Type)
{
    public static OptionalStorage Choose(IMistType payload, CsType type)
    {
        return TypeClasses.Declaration(payload) switch
        {
            StructType or EnumType => new NullableValue(new CsConstructed(new CsNamed("System", "Nullable"), [type])),
            ClassType => new Reference(type),
            _ => throw new UnsupportedConstructException($"optional of {payload.Name}"),
        };
    }

    public CsDefault Absent => new(Type);

    public abstract CsExpression Present(CsExpression value);

    public abstract CsExpression HasValue(CsExpression optional);

    public abstract CsExpression Unwrap(CsExpression optional);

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