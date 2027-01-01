using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Storage;

internal sealed record CarrierLayout(CsNamed Type, bool Result)
{
    public static CarrierLayout? Choose(IMistType type, ClosingNames names)
    {
        if(ResultTypes.Of(type) is { } result)
        {
            Check([result.Success, result.Error]);
            return new CarrierLayout(names.Carrier(type), true);
        }

        if(type is not UnionType union)
        {
            return null;
        }

        Check(union.Constituents);
        return new CarrierLayout(names.Carrier(type), false);
    }

    private static void Check(IEnumerable<IMistType> parts)
    {
        if(parts.Any(part => Representation.Holds(part) == Held.OnStackOnly))
        {
            throw new UnsupportedConstructException("union or Result with stack-only storage");
        }
    }
}