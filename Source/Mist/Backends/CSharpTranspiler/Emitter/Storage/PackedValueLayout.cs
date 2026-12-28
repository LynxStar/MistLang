using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Storage;

internal sealed record PackedValueLayout(int Size, int Pack, CsConstructed Contract, CsSignature? Typed, bool Explicit,
    CsSignature? ObjectEquality, CsSignature? Hash)
{
    private static readonly CsNamed ObjectType = new("System", "Object");
    private static readonly CsNamed BooleanType = new("System", "Boolean");
    private static readonly CsNamed IntegerType = new("System", "Int32");

    public static CsSignature ReserveOverrides(MethodKey key, CsSignature signature, Func<string, string> unique)
    {
        if(key.Declaration.Name is not ("Equals" or "GetHashCode") || !PackedStorage.IsPacked(key.Owner)
            || key.Declaration.ParametersList.Exists(parameter => parameter.Modifier.IsRef) || key.Qualified || !key.Retained.IsEmpty)
        {
            return signature;
        }

        var equality = key.Declaration.Name == "Equals";
        var matches = equality ? signature.Parameters is [var other] && other.RuntimeType == ObjectType : signature.Parameters.IsEmpty;
        if(!matches)
        {
            return signature;
        }

        if(signature is { Static: false, RefResult: false, Access: Accessibility.Public } && key.Arguments.IsEmpty
            && signature.Result == (equality ? BooleanType : IntegerType))
        {
            return signature with
            {
                Name = key.Declaration.Name,
                ObjectOverride = true,
                Parameters = equality ? [ObjectType.NullableReference()] : [],
            };
        }

        return signature.Name == key.Declaration.Name ? signature with { Name = unique(signature.Name) } : signature;
    }

    public static PackedValueLayout Choose(int size, CsType owner, IEnumerable<CsType> contracts, IEnumerable<CsSignature> methods)
    {
        var contract = new CsConstructed(new CsNamed("System", "IEquatable"), [owner]);
        var written = methods.ToArray();
        var implements = contracts.Any(type => Representation.SameType(type, contract));
        var collision = written.Any(method => method is { Name: "Equals", Parameters: [var other] } && other == owner);
        var typed = implements ? null : new CsSignature(owner, "Equals", BooleanType, false, [owner]);
        var equality = written.Any(method => method is { ObjectOverride: true, Name: "Equals" })
            ? null : new CsSignature(owner, "Equals", BooleanType, false, [ObjectType.NullableReference()]);
        var hash = written.Any(method => method is { ObjectOverride: true, Name: "GetHashCode" })
            ? null : new CsSignature(owner, "GetHashCode", IntegerType, false, []);
        return new PackedValueLayout(size, 1, contract, typed, collision, equality, hash);
    }
}