using System.Collections;
using System.Reflection;
using Mist.Generated;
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

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class OperatorAdmissionTests
{
    private static readonly OperatorAdmission Admission = new(new OperandTypeFacts());

    private readonly List<string> log = [];

    private readonly HandBuiltModel built = new();

    [Fact]
    public void TheRulesComeFromTheSelectedAssemblyOnly()
    {
        var selected = typeof(OperatorAdmissionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(OperatorAdmissibility).Assembly;

        Assert.All(
            [
                typeof(OperatorAdmission), typeof(AdmittedOperator), typeof(NumericOperands), typeof(OperatorForms), typeof(BinaryOperatorKind),
                typeof(UnaryOperatorKind), .. typeof(OperandTypeFacts).GetInterfaces(), .. typeof(BinaryOperators).GetInterfaces(),
                .. typeof(ConstantOperand).GetInterfaces(),
            ],
            type =>
            {
                Assert.Equal(selected, type.Assembly.GetName().Name);
                Assert.Equal(selected == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
            });
    }

    [Theory]
    [InlineData("Byte", "Byte", "Int32")]
    [InlineData("Char", "Char", "Int32")]
    [InlineData("SByte", "UInt16", "Int32")]
    [InlineData("UInt32", "Byte", "UInt32")]
    [InlineData("UInt32", "Char", "UInt32")]
    [InlineData("UInt32", "SByte", "Int64")]
    [InlineData("Int16", "UInt32", "Int64")]
    [InlineData("UInt32", "Int64", "Int64")]
    [InlineData("UInt64", "UInt32", "UInt64")]
    [InlineData("Int64", "Single", "Single")]
    [InlineData("Single", "Double", "Double")]
    [InlineData("Double", "Decimal", "Decimal")]
    [InlineData("Boolean", "Int32", null)]
    [InlineData("Int32", "String", null)]
    public void TwoNumbersMeetAtTheFirstTypeThatHoldsBoth(string left, string right, string? expected)
    {
        Assert.Equal(expected is null ? null : $"Standard.{expected}", NumericOperands.Promoted(built.Type(left), built.Type(right)));
    }

    [Theory]
    [InlineData((int)BinaryOperatorKind.BitwiseAnd, "Byte", "Byte", "Byte")]
    [InlineData((int)BinaryOperatorKind.BitwiseOr, "Char", "Char", "Int32")]
    [InlineData((int)BinaryOperatorKind.ExclusiveOr, "UInt32", "Int32", "Int64")]
    [InlineData((int)BinaryOperatorKind.BitwiseOr, "Int64", "UInt64", "UInt64")]
    [InlineData((int)BinaryOperatorKind.LeftShift, "Char", "Int32", "Char")]
    [InlineData((int)BinaryOperatorKind.RightShift, "Byte", "Int64", "Byte")]
    [InlineData((int)BinaryOperatorKind.LeftShift, "Int32", "Double", null)]
    [InlineData((int)BinaryOperatorKind.BitwiseAnd, "Boolean", "Boolean", null)]
    public void ABitwiseResultKeepsOneTypeAndOtherwiseIsTheSums(int op, string left, string right, string? expected)
    {
        Assert.Equal(expected, Binary((BinaryOperatorKind)op, built.Type(left), built.Type(right)).Result?.Name);
    }

    [Theory]
    [InlineData("refined")]
    [InlineData("alias")]
    [InlineData("lifted")]
    [InlineData("unknown value")]
    [InlineData("nested")]
    public void AWrapperIsReadAsTheTypeItCarries(string wrapper)
    {
        var integer = built.Type("Int32");
        IMistType operand = wrapper switch
        {
            "refined" => HandBuiltModel.Refined(integer),
            "alias" => Alias(integer),
            "lifted" => new LiftedType(integer, 3),
            "unknown value" => new UnknownValueType(integer),
            _ => Alias(HandBuiltModel.Refined(new UnknownValueType(Alias(integer)))),
        };

        Assert.Same(integer, Admission.Underlying(operand));
        Assert.Same(integer, Unary(UnaryOperatorKind.Negate, operand).Result);
        Assert.Same(built.Type("Int64"), Binary(BinaryOperatorKind.Add, operand, built.Type("UInt32")).Result);
    }

    [Fact]
    public void AnUnresolvedAliasCarriesNothing()
    {
        var alias = Alias(null);

        Assert.Same(alias, Admission.Underlying(alias));
    }

    [Theory]
    [InlineData((int)BinaryOperatorKind.LogicalAnd, "Boolean", "Boolean", "knows Boolean")]
    [InlineData((int)BinaryOperatorKind.LogicalOr, "UInt64", "Int32", "")]
    [InlineData((int)BinaryOperatorKind.Concatenate, "UInt64", "Int32", "knows String")]
    [InlineData((int)BinaryOperatorKind.BitwiseAnd, "UInt64", "Int32", "knows UInt64")]
    [InlineData((int)BinaryOperatorKind.LeftShift, "UInt64", "Int32", "")]
    [InlineData((int)BinaryOperatorKind.Subtract, "UInt64", "Int32", "selects Minus")]
    [InlineData((int)BinaryOperatorKind.Subtract, "Int64", "Int32", "selects Minus, knows Int64")]
    [InlineData((int)BinaryOperatorKind.LessThan, "String", "String", "selects LessThan")]
    public void OnlyWhatTheFormNeedsIsAsked(int op, string left, string right, string asked)
    {
        _ = Binary((BinaryOperatorKind)op, built.Type(left), built.Type(right));

        Assert.Equal(asked, string.Join(", ", log));
    }

    [Theory]
    [InlineData("failed", true)]
    [InlineData("not projected", true)]
    [InlineData("method group", true)]
    [InlineData("unknown", false)]
    [InlineData("union", false)]
    public void AnOperandWithoutATypeOfItsOwnIsSettledBeforeAnyOperatorIsSought(string form, bool defers)
    {
        IMistType operand = form switch
        {
            "failed" => ErrorType.Instance,
            "not projected" => NotProjectedType.Instance,
            "method group" => MethodGroupType.Instance,
            "unknown" => UnknownType.Instance,
            _ => new UnionType([built.Type("Int32"), built.Type("String")]),
        };
        var open = new TypeParameter("T", 0, new Scope(null), null);

        Assert.Same(defers ? operand : null, Binary(BinaryOperatorKind.Add, operand, built.Type("Int32")).Result);
        Assert.Same(defers ? operand : null, Binary(BinaryOperatorKind.Equal, operand, open).Result);
        Assert.Same(operand, Binary(BinaryOperatorKind.Add, operand, open).Result);
        Assert.Same(defers && form != "failed" ? operand : null, Unary(UnaryOperatorKind.Negate, operand).Result);
        Assert.Empty(log);
    }

    [Fact]
    public void AnOpenOperandPassesOverAnIntrinsicOperatorEvenInATie()
    {
        var open = new TypeParameter("T", 0, new Scope(null), null);
        var integer = built.Type("Int32");
        var written = Operator(integer, isIntrinsic: false);
        var intrinsic = Operator(integer, isIntrinsic: true);

        Assert.Same(open, Binary(BinaryOperatorKind.Add, open, integer, answer: new(intrinsic, [])).Result);
        Assert.Same(open, Binary(BinaryOperatorKind.Add, open, integer, answer: new(null, [written, intrinsic])).Result);
        Assert.Same(integer, Binary(BinaryOperatorKind.Add, open, integer, answer: new(written, [])).Result);
        Assert.Same(integer, Binary(BinaryOperatorKind.Equal, open, integer, answer: new(intrinsic, [])).Result);
    }

    [Fact]
    public void ADeclaredTieIsKeptWholeWithoutAResult()
    {
        var integer = built.Type("Int32");
        var tie = new OperatorOutcome(null, [Operator(integer, isIntrinsic: false), Operator(integer, isIntrinsic: false)]);

        var binary = Binary(BinaryOperatorKind.Add, integer, integer, answer: tie);
        var unary = Unary(UnaryOperatorKind.Negate, integer, tie);

        Assert.Null(binary.Result);
        Assert.Same(tie, binary.Declared);
        Assert.Null(unary.Result);
        Assert.Same(tie, unary.Declared);
    }

    [Theory]
    [InlineData("String", true)]
    [InlineData("Int32", false)]
    public void APackedEnumJoinsTextAndNothingElse(string other, bool joins)
    {
        var packed = HandBuiltModel.Enum("Access", built.Type("Byte"));
        packed.Packing = new PackedRegion(HandBuiltModel.Node(), true, null, null);

        Assert.Equal(joins ? "String" : null, Binary(BinaryOperatorKind.Add, packed, built.Type(other)).Result?.Name);
        Assert.Equal(joins ? "String" : null, Binary(BinaryOperatorKind.Concatenate, built.Type(other), packed).Result?.Name);
        Assert.Equal("Boolean", Binary(BinaryOperatorKind.Equal, packed, packed).Result?.Name);
        Assert.Null(Binary(BinaryOperatorKind.Equal, packed, built.Type(other)).Result);
    }

    [Theory]
    [InlineData("Standard", "Byte", true)]
    [InlineData("System", "IntPtr", true)]
    [InlineData("Standard", "Boolean", false)]
    public void AnEnumIsOrderedOnlyWhereItsBaseIsANumber(string space, string name, bool ordered)
    {
        var level = HandBuiltModel.Enum("Level", new StructType(name, space, new Scope(null), null, null));

        Assert.Equal(ordered, Binary(BinaryOperatorKind.LessThan, level, level).Result is not null);
        Assert.NotNull(Binary(BinaryOperatorKind.Equal, level, level).Result);
    }

    [Theory]
    [InlineData(MistAssemblyKind.Ambient, true)]
    [InlineData(MistAssemblyKind.Standard, true)]
    [InlineData(MistAssemblyKind.Self, false)]
    public void AForeignTypeEqualsItselfAndAMistClassDeclaresItsEquality(MistAssemblyKind kind, bool admitted)
    {
        var assembly = new MistAssembly("Probe", kind);
        var held = new ClassType("Held", "Probe", new Scope(null), null, null) { Assembly = assembly };
        var other = new ClassType("Other", "Probe", new Scope(null), null, null) { Assembly = assembly };

        Assert.Equal(admitted, Binary(BinaryOperatorKind.Equal, held, held).Result is not null);
        Assert.Null(Binary(BinaryOperatorKind.Equal, held, other).Result);
    }

    [Fact]
    public void ConstantsAreReadAsWrittenLeftFirstUnlessASignedOneMeetsAUInt64()
    {
        Assert.Equal([1, 2], Admission.Constants(Constant("left", "Int32", 1), Constant("right", "Int64", 2)));
        Assert.Equal(["left written", "right written"], log);
        log.Clear();

        Assert.Equal([5, null], Admission.Constants(Constant("left", "Int32", 5), Constant("right", "UInt64", null)));
        Assert.Equal(["left evaluated", "right written"], log);
    }

    [Theory]
    [InlineData(7, true, 7, "signed evaluated")]
    [InlineData(null, true, 0, "signed evaluated, signed awaits")]
    [InlineData(null, false, null, "signed evaluated, signed awaits")]
    public void AnUnboundMemberIsSoughtOnlyWhereNoValueIsKnown(int? value, bool awaits, int? expected, string asked)
    {
        var signed = Constant("signed", "Int32", value);
        signed.Awaits = awaits;
        var same = Constant("outer", "Int32", null);
        same.IdentityOperand = signed;

        Assert.Equal([null, expected], Admission.Constants(Constant("wide", "UInt64", null), same));
        Assert.Equal($"wide written, {asked}", string.Join(", ", log));
    }

    [Fact]
    public void ASwitchStopsAtTheFirstArmThatDoesNotConvert()
    {
        var choice = Constant("choice", "Int32", null);
        choice.Arms = [Constant("first", "Int32", 3), Constant("negative", "Int32", -1), Constant("never", "Int32", 4)];

        Assert.Equal([null, null], Admission.Constants(Constant("wide", "UInt64", null), choice));
        Assert.Equal(["wide written", "first evaluated", "negative evaluated"], log);
    }

    [Theory]
    [InlineData(-1, null, "reads arm 0")]
    [InlineData(3, 0, "reads arm 0, reads arm 1")]
    public void ABoundSwitchReadsNoArmPastTheFirstThatDoesNotConvert(int first, int? expected, string asked)
    {
        var node = HandBuiltModel.Node();
        var integer = built.Type("Int32");
        var arms = new[] { first, 4 }.Select(value =>
            new SwitchArm(node, new CatchAllPattern(node, integer, null), null, HandBuiltModel.Literal(integer, value)));
        var choice = new SwitchExpression(node, HandBuiltModel.Literal(integer, 1), new LoggedArms([.. arms], log), integer);

        Assert.Equal([null, expected], OperatorAdmissibility.ConstantsOf(HandBuiltModel.Literal(built.Type("UInt64")), choice));
        Assert.Equal(asked, string.Join(", ", log));
    }

    private static TypeAlias Alias(IMistType? aliased)
    {
        return new TypeAlias("Named", "Probe", new Scope(null), null, new TypeAliasDeclarationNode()) { AliasedType = aliased };
    }

    private static ClosedOperator Operator(IMistType type, bool isIntrinsic)
    {
        var declaration = new Operator(OperatorKind.Plus, type, [new Parameter("left", type), new Parameter("right", type)],
            new MemberModifiers { IsStatic = true, IsIntrinsic = isIntrinsic });
        return new ClosedOperator(declaration, type, TypeSubstitution.Empty, [type, type], type);
    }

    private AdmittedOperator Binary(BinaryOperatorKind op, IMistType left, IMistType right, OperatorOutcome? answer = null)
    {
        return Admission.Binary(op, left, right, null, new Operators(built, answer, log));
    }

    private AdmittedOperator Unary(UnaryOperatorKind op, IMistType operand, OperatorOutcome? answer = null)
    {
        return Admission.Unary(op, operand, new Operators(built, answer, log));
    }

    private Operand Constant(string name, string type, int? value)
    {
        return new Operand(name, built.Type(type), value, log);
    }

    private sealed class Operators(HandBuiltModel built, OperatorOutcome? answer, List<string> log) : IBinaryOperators
    {
        public OperatorOutcome Select(OperatorKind kind, IReadOnlyList<IMistType> operands)
        {
            log.Add($"selects {kind}");
            return answer ?? new OperatorOutcome(null, []);
        }

        public IMistType ReturnType(IOperatorCandidate chosen)
        {
            return ((ClosedOperator)chosen).ReturnType;
        }

        public IMistType Known(string name)
        {
            var type = built.Type(name["Standard.".Length..]);
            log.Add($"knows {type.Name}");
            return type;
        }

        public bool JoinsText(IMistType operand)
        {
            throw new InvalidOperationException("Only a ref struct is asked whether it joins text.");
        }
    }

    private sealed class LoggedArms(SwitchArm[] arms, List<string> log) : IReadOnlyList<SwitchArm>
    {
        public int Count => arms.Length;

        public SwitchArm this[int index]
        {
            get
            {
                log.Add($"reads arm {index}");
                return arms[index];
            }
        }

        public IEnumerator<SwitchArm> GetEnumerator()
        {
            for(var index = 0; index < arms.Length; index++)
            {
                yield return this[index];
            }
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }

    private sealed class Operand(string name, IMistType type, int? value, List<string> log) : IConstantOperand
    {
        public IMistType Type => type;

        public IConstantOperand? IdentityOperand { get; set; }

        public IEnumerable<IConstantOperand>? Arms { get; set; }

        public bool Awaits { get; set; }

        public Int128? Written()
        {
            log.Add($"{name} written");
            return value;
        }

        public Int128? Evaluate()
        {
            log.Add($"{name} evaluated");
            return value;
        }

        public bool AwaitsMember()
        {
            log.Add($"{name} awaits");
            return Awaits;
        }
    }
}