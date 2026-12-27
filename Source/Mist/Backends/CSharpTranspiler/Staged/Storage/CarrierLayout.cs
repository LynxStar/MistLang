using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Storage;

internal sealed record CarrierLayout(CsNamed Type, bool Result)
{
    public static CarrierLayout? Choose(IMistType type, HashSet<string> reserved, Func<string, string> unique)
    {
        if(ResultTypes.Of(type) is { } result)
        {
            Check([result.Success, result.Error]);
            return new CarrierLayout(new CsNamed("", unique("Result")), true);
        }

        if(type is not UnionType union)
        {
            return null;
        }

        Check(union.Constituents);
        var parts = union.Constituents.Select(part => TypeClasses.Unaliased(part).Name).Order(StringComparer.Ordinal);
        var name = "Union_" + string.Join("_", parts);
        if(name.Length > 120 || name.Any(c => !char.IsLetterOrDigit(c) && c != '_') || !reserved.Add(name))
        {
            name = unique("Union");
        }

        return new CarrierLayout(new CsNamed("", name), false);
    }

    private static void Check(IEnumerable<IMistType> parts)
    {
        if(parts.Any(part => Representation.Holds(part) == Held.OnStackOnly))
        {
            throw new UnsupportedConstructException("union or Result with stack-only storage");
        }
    }
}