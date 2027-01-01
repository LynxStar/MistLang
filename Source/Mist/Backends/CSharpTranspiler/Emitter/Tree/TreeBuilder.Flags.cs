using System.Collections.Immutable;
using System.Numerics;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Conversion = Mist.Backends.CSharpTranspiler.Emitter.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Emitter.Tree;

internal sealed partial class TreeBuilder
{
    private static readonly CsNamed ByteType = new("System", "Byte");
    private static readonly CsNamed WordType = new("System", "UInt64");

    private CsExpression EnumBits(Conversion conversion)
    {
        var target = TypeClasses.Unaliased(conversion.Type);
        var type = (CsNamed)representation.Types[target];
        var value = Value(conversion.Value);
        if(!representation.Layouts.TryGetValue(target, out var layout) || layout.Flags is not { } flags)
        {
            return new CsCast(type, value);
        }

        if(TypeClasses.Unaliased(conversion.Value.Type) is EnumType)
        {
            return new CsNew(type, [.. flags.Offsets.Select(i => new CsMember(value, $"__b{i}"))]);
        }

        return new CsCall(new CsMember(new CsTypeName(type), "__FromNumber"), [new CsCast(WordType, value)]);
    }

    private sealed class FlagWrapper(CsNamed owner, FlagLayout layout, EnumDefinition definition)
    {
        private readonly FlagValues flags = definition.Flags!;

        public CsDeclaration Declaration(Accessibility access)
        {
            var storage = layout.Offsets.Select(i => new CsField(Accessibility.Internal, false, true, ByteType, $"__b{i}", null) { Offset = i });
            var members = definition.Variants.Select(variant => new CsField(Accessibility.Public, true, true, owner, variant.Member.Name,
                Constant(variant.Member.FlagBits!.Value)));
            return new CsDeclaration(owner, access, CsKind.Struct, false, false, [], [.. storage, .. members], [.. Methods()])
            {
                Readonly = true,
                ExplicitSize = layout.Size,
            };
        }

        private CsNew Constant(BigInteger bits)
        {
            return new CsNew(owner, [.. layout.Offsets.Select(i => new CsLiteral(FlagLayout.Byte(bits, i), ByteType))]);
        }

        private IEnumerable<CsMethod> Methods()
        {
            if(!layout.Offsets.IsEmpty)
            {
                var args = layout.Offsets.Select(i => new CsLocal($"b{i}", ByteType, false)).ToImmutableArray();
                var constructor = new CsSignature(owner, owner.Name, null, false, [.. args.Select(arg => arg.Type)]);
                var stores = args.Select(arg => new CsAssign(new CsMember(new CsThis(), "__" + arg.Hint), new CsVariable(arg)));
                yield return new CsMethod(Accessibility.Internal, constructor, args, null, new CsBlock([.. stores]));
            }

            yield return Binary(CsBinaryKind.BitwiseAnd);
            yield return Binary(CsBinaryKind.BitwiseOr);
            yield return Binary(CsBinaryKind.ExclusiveOr);
            var operand = new CsLocal("operand", owner, false);
            var complement = new CsBinary(CsBinaryKind.ExclusiveOr, new CsVariable(operand), Constant(flags.Mask));
            yield return new CsMethod(Accessibility.Public, new CsSignature(owner, "op_OnesComplement", owner, true, [owner]),
                [operand], null, new CsBlock([new CsReturn(complement)]))
            { Complement = true };
            yield return Text();
            if(layout.Size <= 8)
            {
                yield return Number();
                yield return FromNumber();
            }
        }

        private CsMethod Binary(CsBinaryKind kind)
        {
            var left = new CsLocal("left", owner, false);
            var right = new CsLocal("right", owner, false);
            var parts = layout.Offsets.Select(i => new CsCast(ByteType, new CsBinary(kind,
                new CsMember(new CsVariable(left), $"__b{i}"), new CsMember(new CsVariable(right), $"__b{i}"))));
            return new CsMethod(Accessibility.Public, new CsSignature(owner, kind.ToString(), owner, true, [owner, owner]),
                [left, right], null, new CsBlock([new CsReturn(new CsNew(owner, [.. parts]))]))
            { BinaryOperator = kind };
        }

        private CsMethod Number()
        {
            CsExpression number = new CsLiteral(0, WordType);
            foreach(var offset in layout.Offsets)
            {
                var part = new CsCast(WordType, new CsMember(new CsThis(), $"__b{offset}"));
                var shifted = new CsBinary(CsBinaryKind.LeftShift, part, new CsLiteral(8 * offset, IntegerType));
                number = new CsBinary(CsBinaryKind.BitwiseOr, number, shifted);
            }

            return new CsMethod(Accessibility.Internal, new CsSignature(owner, "__Number", WordType, false, []),
                [], null, new CsBlock([new CsReturn(number)]));
        }

        private CsMethod FromNumber()
        {
            var word = new CsLocal("word", WordType, false);
            var parts = layout.Offsets.Select(i => new CsCast(ByteType, new CsBinary(CsBinaryKind.RightShift,
                new CsVariable(word), new CsLiteral(8 * i, IntegerType))));
            return new CsMethod(Accessibility.Internal, new CsSignature(owner, "__FromNumber", owner, true, [WordType]),
                [word], null, new CsBlock([new CsReturn(new CsNew(owner, [.. parts]))]));
        }

        private CsMethod Text()
        {
            var body = ImmutableArray.CreateBuilder<CsStatement>();
            var remaining = new CsLocal("remaining", owner, false);
            var text = new CsLocal("text", TextType, false);
            var tail = new CsVariable(text);
            var rest = new CsVariable(remaining);
            var empty = new CsLiteral("", TextType);
            var any = new CsBinary(CsBinaryKind.NotEqual, tail, empty);
            body.Add(new CsDeclarationStatement(remaining, new CsThis()));
            body.Add(new CsDeclarationStatement(text, empty));
            foreach(var member in flags.Descending)
            {
                var mask = new CsMember(new CsTypeName(owner), member.Name);
                var test = Equal(new CsBinary(CsBinaryKind.BitwiseAnd, rest, mask), mask);
                var remove = new CsAssign(rest, new CsBinary(CsBinaryKind.ExclusiveOr, rest, mask));
                var suffix = new CsConditional(any, new CsBinary(CsBinaryKind.Add, new CsLiteral(", ", TextType), tail), empty);
                var prepend = new CsAssign(tail, new CsBinary(CsBinaryKind.Add, new CsLiteral(member.Name, TextType), suffix));
                body.Add(new CsIf(test, new CsBlock([remove, prepend]), null));
            }

            body.Add(new CsReturn(new CsConditional(any, tail, new CsLiteral(flags.EmptyText, TextType))));
            return new CsMethod(Accessibility.Public, new CsSignature(owner, "ToString", TextType, false, []),
                [], null, new CsBlock(body.ToImmutable()), Override: true);
        }
    }
}