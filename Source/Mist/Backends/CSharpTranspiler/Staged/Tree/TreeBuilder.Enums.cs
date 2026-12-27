using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.Backends.CSharpTranspiler.Staged.Storage;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Conversion = Mist.Backends.CSharpTranspiler.Staged.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Staged.Tree;

internal sealed partial class TreeBuilder
{
    private static readonly CsNamed ObjectType = new("System", "Object");
    private static readonly CsNamed IntegerType = new("System", "Int32");
    private static readonly CsNamed BooleanType = new("System", "Boolean");
    private static readonly CsNamed TextType = new("System", "String");

    private static CsCall Equal(CsExpression left, CsExpression right)
    {
        return new CsCall(new CsMember(new CsTypeName(ObjectType), "Equals"), [left, right]);
    }

    private CsExpression? EnumInitializer(IMistType type)
    {
        var key = TypeClasses.Unaliased(type);
        return representation.Layouts.TryGetValue(key, out var layout) && layout.EnumDefault is { } member
            ? new CsMember(new CsTypeName((CsNamed)representation.Types[key]), member.Name) : null;
    }

    private CsExpression EnumPayload(Conversion conversion)
    {
        var source = TypeClasses.Unaliased(conversion.Value.Type);
        var value = Value(conversion.Value);
        if(representation.Layouts.TryGetValue(source, out var layout) && layout.Kind == CsKind.Struct)
        {
            return layout.Flags is null ? new CsMember(value, "Value")
                : new CsCast(representation.Types[conversion.Type], new CsCall(new CsMember(value, "__Number"), []));
        }

        return new CsCast(representation.Types[conversion.Type], value);
    }

    private CsFile EnumFile(ClosedType type, EnumType enumeration, TypeLayout layout)
    {
        var owner = (CsNamed)representation.Types[type.Type];
        var definition = type.Enumeration!;
        var payload = representation.Types[definition.Payload];
        var access = ProgramFacts.TypeAccess(type.Type);
        var origin = FacadeTypeSelection.OriginOf(enumeration.Assembly);
        if(layout.Kind == CsKind.Enum)
        {
            var members = definition.Variants.Select(variant => new CsField(Accessibility.Public, true, true, owner, variant.Member.Name,
                new CsLiteral(variant.Number!.Value, payload)));
            return new CsFile(origin, new CsDeclaration(owner, access, CsKind.Enum, false, false, [(CsNamed)payload], [.. members], [])
            {
                Flags = enumeration.IsFlags,
            });
        }

        if(layout.Flags is { } flags)
        {
            return new CsFile(origin, new FlagWrapper(owner, flags, definition).Declaration(access));
        }

        var initializers = type.Members.ToDictionary(member => ((MemberBody)member.Signature.Key.Declaration).Origin);
        CsExpression initial(EnumVariant variant)
        {
            return variant.Number is { } literal ? new CsLiteral(literal, payload)
                : new CsCall(Target(initializers[variant.Member].Signature.Key, null), []);
        }

        var wrapper = new EnumWrapper(owner, payload, definition);
        return new CsFile(origin, new CsDeclaration(owner, access, CsKind.Struct, false, false, [],
            [.. wrapper.Fields(initial)], [.. type.Members.Select(member => MethodOf(member, type.Overrides)), .. wrapper.Methods()])
        { Readonly = true });
    }

    private sealed class EnumWrapper(CsNamed owner, CsType payload, EnumDefinition definition)
    {
        private readonly CsNamed index = new("System", definition.Variants.Length <= 256 ? "Byte" : definition.Variants.Length <= 65536 ? "UInt16" : "UInt32");
        private readonly CsMember position = new(new CsThis(), "__position");
        private readonly CsTypeName host = new(owner);

        private readonly int first = definition.Default is null ? 0 : definition.Variants.TakeWhile(variant => variant.Member != definition.Default).Count();

        private int Position(int ordinal)
        {
            return first > 0 && ordinal == first ? 0 : first > 0 && ordinal == 0 ? first : ordinal;
        }

        public IEnumerable<CsField> Fields(Func<EnumVariant, CsExpression> initial)
        {
            yield return new CsField(Accessibility.Internal, false, true, index, position.Name, null);
            foreach(var (i, variant) in definition.Variants.Index())
            {
                var value = new CsNew(owner, [new CsLiteral(Position(i), index), new CsLiteral(true, BooleanType)]);
                yield return new CsField(Accessibility.Public, true, true, owner, variant.Member.Name, value);
            }

            foreach(var (i, variant) in definition.Variants.Index())
            {
                yield return new CsField(Accessibility.Private, true, true, payload, $"__payload{i}", initial(variant));
            }
        }

        public IEnumerable<CsMethod> Methods()
        {
            var tag = new CsLocal("tag", index, false);
            var marker = new CsLocal("_", BooleanType, false);
            yield return new CsMethod(Accessibility.Private, new CsSignature(owner, owner.Name, null, false, [index, BooleanType]),
                [tag, marker], null, new CsBlock([new CsAssign(position, new CsVariable(tag))]));
            yield return Select("Value", payload, (i, _) => new CsMember(host, $"__payload{i}"), getter: true);
            yield return Select("ToString", TextType, (_, variant) => new CsLiteral(variant.Member.Name, TextType), getter: false);

            var other = new CsLocal("other", ObjectType, false);
            var typed = new CsCast(owner, new CsVariable(other));
            var same = new CsBinary(CsBinaryKind.Equal, position, new CsMember(typed, position.Name));
            var value = new CsMember(new CsThis(), "Value");
            var equal = definition.Equality == EnumComparison.MemberOrPayload
                ? new CsBinary(CsBinaryKind.OrElse, same, Equal(value, new CsMember(typed, "Value"))) : same;
            var test = new CsBinary(CsBinaryKind.AndAlso, new CsIs(new CsVariable(other), owner), equal);
            yield return new CsMethod(Accessibility.Public, new CsSignature(owner, "Equals", BooleanType, false, [ObjectType]),
                [other], null, new CsBlock([new CsReturn(test)]), Override: true);
            var hash = new CsCall(new CsMember(new CsTypeName(new CsNamed("System", "HashCode")), "Combine"), [value]);
            yield return new CsMethod(Accessibility.Public, new CsSignature(owner, "GetHashCode", IntegerType, false, []),
                [], null, new CsBlock([new CsReturn(hash)]), Override: true);

            if(payload != ObjectType && definition.Payload is not AbstractType)
            {
                var source = new CsLocal("member", owner, false);
                yield return new CsMethod(Accessibility.Public, new CsSignature(owner, "op_Implicit", payload, true, [owner]),
                    [source], null, new CsBlock([new CsReturn(new CsMember(new CsVariable(source), "Value"))]), Conversion: true);
            }

            yield return JsonConstructor();
        }

        private CsMethod Select(string name, CsType result, Func<int, EnumVariant, CsExpression> select, bool getter)
        {
            var body = ImmutableArray.CreateBuilder<CsStatement>();
            foreach(var (i, variant) in definition.Variants.Index())
            {
                var test = new CsBinary(CsBinaryKind.Equal, position, new CsLiteral(Position(i), index));
                body.Add(new CsIf(test, new CsBlock([new CsReturn(select(i, variant))]), null));
            }

            body.Add(new CsThrow(new CsNamed("System", "InvalidOperationException")));
            return new CsMethod(Accessibility.Public, new CsSignature(owner, name, result, false, []), [], null,
                new CsBlock(body.ToImmutable()), Getter: getter, Override: !getter);
        }

        private CsMethod JsonConstructor()
        {
            var input = new CsLocal("value", payload, false);
            var body = ImmutableArray.CreateBuilder<CsStatement>();
            var serializer = new CsMember(new CsTypeName(new CsNamed("System.Text.Json", "JsonSerializer")), "Serialize");
            void match(bool json)
            {
                CsExpression read(CsExpression value)
                {
                    return json ? new CsCall(serializer, [value]) : value;
                }

                foreach(var (i, variant) in definition.Variants.Index())
                {
                    var test = Equal(read(new CsVariable(input)), read(new CsMember(host, $"__payload{i}")));
                    var success = new CsBlock([new CsAssign(new CsThis(), new CsMember(host, variant.Member.Name)), new CsReturn(null)]);
                    body.Add(new CsIf(test, success, null));
                }
            }

            match(false);
            if(!TypeClasses.IsPrimitive(definition.Payload))
            {
                match(true);
            }

            body.Add(new CsThrow(new CsNamed("System.Text.Json", "JsonException")));
            return new CsMethod(Accessibility.Public, new CsSignature(owner, owner.Name, null, false, [payload]), [input], null,
                new CsBlock(body.ToImmutable()))
            { JsonConstructor = true };
        }
    }
}