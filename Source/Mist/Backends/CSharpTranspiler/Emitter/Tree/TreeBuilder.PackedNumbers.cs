using System.Numerics;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Model.Enums;
using Conversion = Mist.Backends.CSharpTranspiler.Emitter.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Emitter.Tree;

internal sealed partial class TreeBuilder
{
    private CsExpression PackedCast(Conversion operation)
    {
        var value = Value(operation.Value);
        if(operation.Kind == ConvertKind.PackNumber)
        {
            return new CsCast(representation.Types[operation.Type], new CsCall(new CsMember(value, "__ToNumber"), []));
        }

        var width = PackedFacts.Width(operation.Value.Type);
        var bits = new CsBinary(CsBinaryKind.BitwiseAnd, new CsCast(WordType, value), Word((BigInteger.One << width) - 1));
        var type = representation.Types[TypeClasses.Payload(operation.Type)!];
        return new CsCall(new CsMember(new CsTypeName(type), "__FromNumber"), [bits]);
    }

    private IEnumerable<CsMethod> PackedNumbers(CsDeclaration declaration, PackedRegionLayout region, Func<int, string> name)
    {
        var owner = declaration.Type;
        var parts = new List<(string Name, CsExpression Value)>();
        var leaves = region.Components.SelectMany(component => component.Leaves);
        var mask = leaves.Aggregate(BigInteger.Zero, (bits, leaf) => bits | (leaf.Mask << leaf.Offset));
        var bias = leaves.Aggregate(BigInteger.Zero, (bits, leaf) => bits | ((leaf.Default & leaf.Mask) << leaf.Offset));
        var optional = new OptionalStorage.Slot(owner, BooleanType);
        var result = new CsLocal("result", owner, false);
        var parameter = new CsLocal("number", WordType, false);
        var number = new CsVariable(parameter);
        CsExpression packed = Word(bias);
        var decoded = new CsVariable(result);
        for(var i = 0; i < region.Size; i++)
        {
            var used = FlagLayout.Byte(mask, i);
            if(used == 0)
            {
                continue;
            }

            var field = new CsMember(new CsThis(), name(i));
            packed = new CsBinary(CsBinaryKind.ExclusiveOr, packed, Shift(new CsCast(WordType, field), i * 8));
            var part = new CsBinary(CsBinaryKind.BitwiseAnd, Shift(number, -8 * i), Word(used));
            parts.Add((name(i), new CsCast(ByteType, new CsBinary(CsBinaryKind.ExclusiveOr, part, Word(FlagLayout.Byte(bias, i))))));
        }

        var body = new List<CsStatement>();
        if(declaration.Readonly)
        {
            var shape = StorageConstructor.Create(owner, [.. parts.Select(part => part.Name)], parts.Select(_ => ByteType),
                declaration.Methods.Where(method => method.Signature.Result is null).Select(method => method.Parameters.Length));
            yield return StorageMethod(shape, parts.ToDictionary(part => part.Name,
                part => new CsField(Accessibility.Private, false, true, ByteType, part.Name, null)));
            body.Add(new CsDeclarationStatement(result, new CsNew(owner, StorageArguments(shape, parts.Select(part => part.Value)))));
        }
        else
        {
            body.Add(new CsDeclarationStatement(result, new CsDefault(owner)));
            body.AddRange(parts.Select(part => new CsAssign(new CsMember(decoded, part.Name), part.Value)));
        }

        yield return new CsMethod(Accessibility.Internal, new CsSignature(owner, "__ToNumber", WordType, false, []),
            [], null, new CsBlock([new CsReturn(packed)]));

        CsExpression valid = new CsBinary(CsBinaryKind.LessOrEqual, number, Word((BigInteger.One << (8 * region.Size)) - 1));
        foreach(var component in region.Components)
        {
            foreach(var leaf in component.Leaves)
            {
                var bits = new CsBinary(CsBinaryKind.BitwiseAnd, Shift(number, -leaf.Offset), Word(leaf.Mask));
                if(!leaf.Variants.IsEmpty)
                {
                    var known = leaf.Variants.Select(variant => new CsBinary(CsBinaryKind.Equal, bits, Word(variant.Number & leaf.Mask)))
                        .Aggregate((a, b) => new CsBinary(CsBinaryKind.OrElse, a, b));
                    valid = new CsBinary(CsBinaryKind.AndAlso, valid, known);
                }

                if(!leaf.Ranges.IsEmpty)
                {
                    var value = PathOf(new CsMember(decoded, component.Name), leaf);
                    CsBinary inside(PackedRange range)
                    {
                        var low = new CsLiteral(range.Low, leaf.Type);
                        var high = new CsLiteral(range.High, leaf.Type);
                        return range.Low.Equals(range.High) ? new CsBinary(CsBinaryKind.Equal, value, low)
                            : new CsBinary(CsBinaryKind.AndAlso,
                                new CsBinary(range.IncludesLow ? CsBinaryKind.GreaterOrEqual : CsBinaryKind.Greater, value, low),
                                new CsBinary(range.IncludesHigh ? CsBinaryKind.LessOrEqual : CsBinaryKind.Less, value, high));
                    }

                    var allowed = leaf.Ranges.Select(inside).Aggregate((a, b) => new CsBinary(CsBinaryKind.OrElse, a, b));
                    valid = new CsBinary(CsBinaryKind.AndAlso, valid, allowed);
                }
            }
        }

        body.Add(new CsReturn(new CsConditional(valid, optional.Present(decoded), optional.Absent)));
        yield return new CsMethod(Accessibility.Internal, new CsSignature(owner, "__FromNumber", optional.Type, true, [WordType]),
            [parameter], null, new CsBlock([.. body]));
    }
}