using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class OperatorPositionRefusalTests
{
    [Theory]
    [InlineData("arithmetic-on-a-class", "MIST0200")]
    [InlineData("arithmetic-on-a-union", "MIST0200")]
    [InlineData("class-equality-without-operator", "MIST0200")]
    [InlineData("comparison-not-applicable", "MIST0200")]
    [InlineData("conditional-access-on-non-optional", "MIST0205")]
    [InlineData("union-concatenated-with-string", "MIST0200")]
    [InlineData("unknown-concatenated-with-string", "MIST0201")]
    [InlineData("unknown-has-no-members", "MIST0202")]
    [InlineData("unknown-has-no-operators", "MIST0201")]
    [InlineData("coalescing-assignment-not-a-statement", "MIST0206")]
    [InlineData("converted-foreach-variable-reassigned", "MIST0207")]
    [InlineData("foreach-variable-reassigned", "MIST0207")]
    [InlineData("readonly-local-coalesced", "MIST0207")]
    [InlineData("readonly-local-reassigned", "MIST0207")]
    [InlineData("readonly-parameter-reassigned", "MIST0207")]
    [InlineData("optional-of-optional", "MIST0213")]
    public void RefusedExpressionKeepsItsDiagnostic(string caseName, string expected)
    {
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        var text = model.Type("String");
        var dog = HandBuiltModel.Class("Dog");
        dog.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        var union = model.Interner.GetOrCreateUnionType([integer, text]);
        MistDiagnostic? binary(BinaryOperatorKind kind, IMistType left, IMistType right)
        {
            return OperatorDecision.Binary(kind, left, right, type => model.Type(type.Name));
        }

        var diagnostic = caseName switch
        {
            "arithmetic-on-a-class" => binary(BinaryOperatorKind.Add, dog, integer),
            "arithmetic-on-a-union" => binary(BinaryOperatorKind.Add, union, integer),
            "class-equality-without-operator" => binary(BinaryOperatorKind.Equal, dog, dog),
            "comparison-not-applicable" => binary(BinaryOperatorKind.LessThan, text, integer),
            "conditional-access-on-non-optional" => OperatorDecision.Conditional(dog),
            "union-concatenated-with-string" => binary(BinaryOperatorKind.Add, union, text),
            "unknown-concatenated-with-string" => binary(BinaryOperatorKind.Add, UnknownType.Instance, text),
            "unknown-has-no-members" => OperatorDecision.Member(UnknownType.Instance),
            "unknown-has-no-operators" => binary(BinaryOperatorKind.Add, UnknownType.Instance, integer),
            "coalescing-assignment-not-a-statement" => PositionDecision.Coalescing(false),
            "optional-of-optional" => PositionDecision.Optional(model.Interner.GetOrCreateUnionType([integer, model.Type("Void")])),
            "readonly-parameter-reassigned" => PositionDecision.Reassignment(Binding(integer, "parameter", isReadonly: true, ByRefDirection.None)),
            _ => PositionDecision.Reassignment(new LocalVariable("each", caseName == "converted-foreach-variable-reassigned" ? HandBuiltModel.Class("Level") : integer) { IsReadonly = true }),
        };

        Assert.True(diagnostic?.Number.Value == expected, $"{caseName}: expected {expected}, got {diagnostic?.Number.Value ?? "silence"}");
    }

    [Theory]
    [InlineData("int", true, true)]
    [InlineData("refined-int", true, true)]
    [InlineData("tuple", true, true)]
    [InlineData("closed-generic-struct", true, true)]
    [InlineData("optional-int", false, false)]
    [InlineData("wider-union-with-void", false, false)]
    [InlineData("union-of-values", true, true)]
    [InlineData("union-of-references", true, true)]
    [InlineData("union-of-refinements-of-one-reference", true, true)]
    [InlineData("union-with-a-type-parameter", false, false)]
    [InlineData("union-with-an-owned-type-parameter", false, false)]
    [InlineData("union-with-an-alias-of-an-optional", false, false)]
    [InlineData("union-with-a-failed-type", false, false)]
    [InlineData("struct-over-an-unknown-value", false, false)]
    [InlineData("struct-over-unknown", false, false)]
    [InlineData("struct-over-a-tuple-of-unknown", false, false)]
    [InlineData("clr-nullable", false, false)]
    [InlineData("alias-of-a-clr-nullable", false, false)]
    [InlineData("void-itself", false, true)]
    [InlineData("type-parameter", false, false)]
    [InlineData("unknown", false, false)]
    [InlineData("failed", false, false)]
    public void CoalescingAValueRequiresAnOptionalLeftOperand(string left, bool refused, bool assignmentRefused)
    {
        var model = new HandBuiltModel();
        var integer = HandBuiltModel.Struct("Int32");
        var none = model.Type("Void");
        var generic = HandBuiltModel.Struct("Box");
        generic.TypeParametersList.Add(new TypeParameter("T", 0, generic.Scope, generic));
        var dependent = HandBuiltModel.Struct("Tag");
        dependent.TypeParametersList.Add(new TypeParameter("N", 0, dependent.Scope, dependent) { IsDependent = true });
        var nullable = new StructType("Nullable<>", "System", null, null, null) { Assembly = MistAssembly.Ambient, ClrMetadataName = "System.Nullable`1" };
        var type = left switch
        {
            "int" => integer,
            "refined-int" => HandBuiltModel.Refined(integer, "Age"),
            "tuple" => new TupleType([integer, integer]),
            "closed-generic-struct" => model.Interner.GetOrCreateConstructedType(generic, [integer]),
            "optional-int" => model.Interner.GetOrCreateUnionType([integer, none]),
            "wider-union-with-void" => model.Interner.GetOrCreateUnionType([integer, model.Type("String"), none]),
            "union-of-values" => new UnionType([integer, model.Type("Boolean")]),
            "union-of-references" => new UnionType([HandBuiltModel.Class("Cat"), HandBuiltModel.Class("Dog")]),
            "union-of-refinements-of-one-reference" => new UnionType([HandBuiltModel.Refined(HandBuiltModel.Class("Cat"), "Big"), HandBuiltModel.Refined(HandBuiltModel.Class("Cat"), "Small")]),
            "union-with-a-type-parameter" => new UnionType([new TypeParameter("T", 0, generic.Scope, generic), integer]),
            "union-with-an-owned-type-parameter" => new UnionType([new QualifiedType(new TypeParameter("T", 0, generic.Scope, generic), OwnershipKind.Owned), integer]),
            "union-with-an-alias-of-an-optional" => new UnionType(
                [new TypeAlias("Maybe", "Probe", null, null, new TypeAliasDeclarationNode()) { AliasedType = new UnionType([integer, none]) }, model.Type("String")]),
            "union-with-a-failed-type" => new UnionType([ErrorType.Instance, integer]),
            "struct-over-an-unknown-value" => model.Interner.GetOrCreateConstructedType(dependent, [model.Interner.GetOrCreateUnknownValue(integer)]),
            "struct-over-unknown" => model.Interner.GetOrCreateConstructedType(generic, [UnknownType.Instance]),
            "struct-over-a-tuple-of-unknown" => model.Interner.GetOrCreateConstructedType(generic, [new TupleType([UnknownType.Instance, integer])]),
            "clr-nullable" => new ConstructedType(nullable, [integer]),
            "alias-of-a-clr-nullable" => new TypeAlias("Maybe", "Probe", null, null, new TypeAliasDeclarationNode()) { AliasedType = new ConstructedType(nullable, [integer]) },
            "void-itself" => new StructType("Void", "Standard", null, null, null),
            "type-parameter" => new TypeParameter("T", 0, generic.Scope, generic),
            "unknown" => UnknownType.Instance,
            _ => ErrorType.Instance,
        };

        Assert.Equal(refused ? "MIST0693" : null, OperatorDecision.Coalescing(type, assigns: false)?.Number.Value);
        Assert.Equal(assignmentRefused ? "MIST0691" : null, OperatorDecision.Coalescing(type, assigns: true)?.Number.Value);
    }

    [Fact]
    public void AdmittedOperatorsAndPositionsRemainSilent()
    {
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");

        Assert.Null(OperatorDecision.Binary(BinaryOperatorKind.Add, integer, integer, type => model.Type(type.Name)));
        Assert.Null(OperatorDecision.Binary(BinaryOperatorKind.Add, ErrorType.Instance, integer, type => model.Type(type.Name)));
        Assert.Null(OperatorDecision.Conditional(model.Interner.GetOrCreateUnionType([integer, model.Type("Void")])));
        Assert.Null(OperatorDecision.Member(integer));
        Assert.Null(PositionDecision.Coalescing(true));
        Assert.Null(PositionDecision.Reassignment(new LocalVariable("mutable", integer)));
        Assert.Null(PositionDecision.Reassignment(Binding(integer, "parameter", isReadonly: false, ByRefDirection.None)));
        Assert.Null(PositionDecision.Optional(integer));
    }

    [Theory]
    [InlineData("local", true, ByRefDirection.None, "local variable")]
    [InlineData("parameter", true, ByRefDirection.None, "parameter")]
    [InlineData("parameter", true, ByRefDirection.In, "parameter")]
    [InlineData("local", false, ByRefDirection.None, null)]
    [InlineData("parameter", false, ByRefDirection.None, null)]
    [InlineData("parameter", false, ByRefDirection.Ref, null)]
    public void AReadonlyBindingIsNamedByWhatItIs(string kind, bool isReadonly, ByRefDirection direction, string? expected)
    {
        var integer = new HandBuiltModel().Type("Int32");

        Assert.Equal(expected, PositionDecision.ReadonlyKind(Binding(integer, kind, isReadonly, direction)));
    }

    [Theory]
    [InlineData((int)BinaryOperatorKind.Add, "Int64", null, true)]
    [InlineData((int)BinaryOperatorKind.Subtract, "Int64", null, true)]
    [InlineData((int)BinaryOperatorKind.LessThan, "Int64", null, true)]
    [InlineData((int)BinaryOperatorKind.Equal, "Int64", null, true)]
    [InlineData((int)BinaryOperatorKind.Multiply, "Int32", null, true)]
    [InlineData((int)BinaryOperatorKind.Add, "Int16", null, true)]
    [InlineData((int)BinaryOperatorKind.Add, "SByte", 1, true)]
    [InlineData((int)BinaryOperatorKind.Add, "Int32", -1, true)]
    [InlineData((int)BinaryOperatorKind.Add, "Int32", 1, false)]
    [InlineData((int)BinaryOperatorKind.LessThan, "Int64", 1, false)]
    [InlineData((int)BinaryOperatorKind.Add, "UInt32", null, false)]
    [InlineData((int)BinaryOperatorKind.Add, "Char", null, false)]
    [InlineData((int)BinaryOperatorKind.Add, "Double", null, false)]
    [InlineData((int)BinaryOperatorKind.BitwiseAnd, "Int64", null, false)]
    public void AUInt64TakesASignedOperandOnlyAsAConstantThatFits(int binary, string other, int? constant, bool refused)
    {
        var kind = (BinaryOperatorKind)binary;
        var model = new HandBuiltModel();
        var (wide, operand) = (model.Type("UInt64"), model.Type(other));
        var expected = refused ? ProgramAnalysisDiagnostics.OperatorNotApplicable : null;

        Assert.Same(expected, OperatorDecision.Binary(kind, wide, operand, type => model.Type(type.Name), constants: [null, constant]));
        Assert.Same(expected, OperatorDecision.Binary(kind, operand, wide, type => model.Type(type.Name), constants: [constant, null]));
    }

    [Theory]
    [InlineData("bound", 7)]
    [InlineData("not bound yet", 0)]
    [InlineData("local", null)]
    public void ASignedOperandBesideAUInt64IsFoldedThroughItsCast(string source, int? expected)
    {
        var model = new HandBuiltModel();
        var integer = new StructType("Int32", "Standard", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        var level = HandBuiltModel.Enum("Level", integer);
        var member = new EnumMember("High", false, source == "bound" ? HandBuiltModel.Literal(integer, 7) : null);
        Expression read = source == "local"
            ? new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("count", integer))
            : new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), level), "High", level, member: new EnumMemberResult(member, level));
        var cast = new CastExpression(HandBuiltModel.Node(), read, integer, [], integer);

        Assert.Equal([null, expected], OperatorAdmissibility.ConstantsOf(HandBuiltModel.Literal(model.Type("UInt64")), cast));
    }

    [Theory]
    [InlineData("constant", false)]
    [InlineData("unsigned", false)]
    [InlineData("nested", false)]
    [InlineData("identity", false)]
    [InlineData("variable", true)]
    [InlineData("negative", true)]
    public void EverySwitchArmMustConvertToUInt64(string source, bool refused)
    {
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        var node = HandBuiltModel.Node();
        var subject = new LocalReferenceExpression(node, new LocalVariable("n", integer));
        var wide = HandBuiltModel.Literal(model.Type("UInt64"), 3UL);
        var result = source == "unsigned" ? model.Type("Int64") : integer;
        SwitchExpression choice(Expression last)
        {
            return new SwitchExpression(node, subject,
                [new SwitchArm(node, new ComparisonPattern(node, integer, ComparisonKind.Equal, HandBuiltModel.Literal(integer, 7)), null, HandBuiltModel.Literal(integer, 10)),
                 new SwitchArm(node, new CatchAllPattern(node, integer, null), null, last)], result);
        }

        var operand = choice(source switch
        {
            "unsigned" => new LocalReferenceExpression(node, new LocalVariable("u", model.Type("UInt32"))),
            "identity" => new AsExpression(node, choice(HandBuiltModel.Literal(integer, 4)), integer, AsConversionKind.Identity, null, integer),
            "nested" => choice(HandBuiltModel.Literal(integer, 4)),
            "variable" => subject,
            "negative" => HandBuiltModel.Literal(integer, -1),
            _ => HandBuiltModel.Literal(integer, 20),
        });
        var expected = refused ? ProgramAnalysisDiagnostics.OperatorNotApplicable : null;

        Assert.Same(expected, OperatorDecision.Binary(BinaryOperatorKind.GreaterThan, wide.Type, result, type => model.Type(type.Name),
            constants: OperatorAdmissibility.ConstantsOf(wide, operand)));
        Assert.Same(expected, OperatorDecision.Binary(BinaryOperatorKind.Subtract, result, wide.Type, type => model.Type(type.Name),
            constants: OperatorAdmissibility.ConstantsOf(operand, wide)));
    }

    [Fact]
    public void AnIdentityAsPreservesTheConstantInsideArithmetic()
    {
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        var node = HandBuiltModel.Node();
        var same = new AsExpression(node, HandBuiltModel.Literal(integer, 5), integer, AsConversionKind.Identity, null, integer);
        var sum = new BinaryExpression(node, same, BinaryOperatorKind.Add, HandBuiltModel.Literal(integer, 1), integer);

        Assert.Equal([null, 6], OperatorAdmissibility.ConstantsOf(HandBuiltModel.Literal(model.Type("UInt64")), sum));
    }

    [Theory]
    [InlineData("or", 3)]
    [InlineData("xor", 3)]
    [InlineData("and", 0)]
    [InlineData("complement", -2)]
    [InlineData("packed", 2)]
    public void UInt64OperandFoldingRespectsFlagStorage(string source, int expected)
    {
        var model = new HandBuiltModel();
        var node = HandBuiltModel.Node();
        var integer = new StructType("Int32", "Standard", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        var flags = HandBuiltModel.Enum("Flags", integer);
        flags.IsFlags = true;
        if(source == "packed")
        {
            flags.Packing = new PackedRegion(node, true, null, null);
            flags.HasFlagBacking = true;
            flags.FlagWidth = 32;
            flags.OwnedFlags = 3;
        }

        Expression read(string name, int value)
        {
            var member = new EnumMember(name, false, HandBuiltModel.Literal(integer, value));
            return new MemberAccessExpression(node, new TypeReferenceExpression(node, flags), name, flags, member: new EnumMemberResult(member, flags));
        }

        var kind = source switch
        {
            "and" => BinaryOperatorKind.BitwiseAnd,
            "xor" => BinaryOperatorKind.ExclusiveOr,
            _ => BinaryOperatorKind.BitwiseOr,
        };
        Expression bits = source is "packed" or "complement"
            ? new UnaryExpression(node, UnaryOperatorKind.BitwiseNot, read("A", 1), flags)
            : new BinaryExpression(node, read("A", 1), kind, read("B", 2), flags);
        var operand = new CastExpression(node, bits, integer, [], integer);

        Assert.Equal([null, expected], OperatorAdmissibility.ConstantsOf(HandBuiltModel.Literal(model.Type("UInt64")), operand));
    }

    private static LocalVariable Binding(IMistType type, string kind, bool isReadonly, ByRefDirection direction)
    {
        var isRef = direction != ByRefDirection.None;
        if(kind == "local")
        {
            return new LocalVariable("total", type) { IsReadonly = isReadonly, IsRef = isRef };
        }

        var modifier = new ParameterModifier(isReadonly, isRef, OwnershipKind.Unrestricted, direction);
        return new LocalVariable("count", type) { IsRef = isRef, Parameter = new Parameter("count", type, modifier) };
    }
}