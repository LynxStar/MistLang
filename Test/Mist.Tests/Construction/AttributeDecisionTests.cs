using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class AttributeDecisionTests
{
    private static readonly ClassType Root = new("Attribute", "System", new Scope(null), null, null);

    private readonly Names names = new();

    [Fact]
    public void OnlyTheSelectedAssemblyProvidesAttributeDecisions()
    {
        var target = typeof(AttributeDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(AttributeBuilder).Assembly;

        foreach(var type in new[]
        {
            typeof(AttributeLookup), typeof(AttributeDeferral), typeof(AttributeBatch), typeof(PendingAttribute), typeof(AttributeTargeting), typeof(AttributeArgument),
            typeof(AttributeArgumentBinding), typeof(IAttributeNames), typeof(IAttributeTypes), typeof(IAttributeTarget), typeof(IAttributeFacts),
            typeof(IAttributeSignature), typeof(IAttributeRanking), typeof(IAttributeValues),
        })
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        }
    }

    [Theory]
    [InlineData("attribute", "attribute", "written", "written")]
    [InlineData("plain", "attribute", "suffixed", "suffixed")]
    [InlineData("value", "attribute", "suffixed", "suffixed")]
    [InlineData("plain", "plain", null, "written")]
    [InlineData("none", "plain", null, "suffixed")]
    [InlineData("value", "plain", null, null)]
    [InlineData("plain", "value", null, "written")]
    [InlineData("none", "value", null, null)]
    [InlineData("cycle", "attribute", "suffixed", "suffixed")]
    [InlineData("none", "none", null, null)]
    public void AnAttributeWinsBeforeTheFallbackWhichAWrittenValueForbids(string written, string suffixed, string? verified, string? final)
    {
        names.Declared["Mark"] = Shape(written);
        names.Declared["MarkAttribute"] = Shape(suffixed);

        Assert.Same(expected(verified), AttributeLookup.Find(Written("[Mark]"), allowFallback: false, names, TypeReading.Instance));
        Assert.Same(expected(final), AttributeLookup.Find(Written("[Mark]"), allowFallback: true, names, TypeReading.Instance));

        IMistType? expected(string? spelling)
        {
            return spelling is null ? null : names.Declared[spelling == "written" ? "Mark" : "MarkAttribute"]!.Type;
        }
    }

    [Theory]
    [InlineData("[Mark]", "Mark, MarkAttribute")]
    [InlineData("[Probe.Mark]", "Probe.Mark, Probe.MarkAttribute")]
    [InlineData("[Probe.Mark<Int32>]", "Probe.Mark<>, Probe.MarkAttribute<>")]
    [InlineData("[Mark<Int32, String, Int32>]", "Mark<,,>, MarkAttribute<,,>")]
    public void BothSpellingsAreAskedOnceWrittenFirstAtTheWrittenArity(string text, string asked)
    {
        Assert.Null(AttributeLookup.Find(Written(text), allowFallback: true, names, TypeReading.Instance));
        Assert.Equal(asked, string.Join(", ", names.Asked));
    }

    [Theory]
    [InlineData("[Mark<Int32>]", "none", "unresolved Mark<>, open")]
    [InlineData("[Mark]", "attribute", "record, open")]
    [InlineData("[Mark<Int32>]", "attribute", "record, construct, open")]
    [InlineData("[Mark<Int32>]", "alias", "record, expand, open")]
    public void AVerifiedDefinitionIsClosedWithoutAnotherLookup(string text, string definition, string steps)
    {
        var verified = Shape(definition)?.Type;
        var types = new Types(names);

        var found = AttributeLookup.Resolve(Written(text), verified, types, TypeReading.Instance);

        Assert.Equal(steps, string.Join(", ", types.Steps));
        Assert.Equal(verified is null ? 2 : 0, names.Asked.Count);
        Assert.NotSame(ErrorType.Instance, found);

        types.Open = true;
        Assert.Same(ErrorType.Instance, AttributeLookup.Resolve(Written(text), verified, types, TypeReading.Instance));
    }

    [Fact]
    public void NestedBatchesKeepTheirOwnOrderAndTheEnclosingOneResumes()
    {
        var deferral = new AttributeDeferral();
        var target = new Target(names);

        var outer = deferral.Open();
        take("[A, B][C]");
        var inner = deferral.Open();
        take("[D]");
        deferral.Close(inner);
        take("[E]");
        deferral.Close(outer);
        Assert.Empty(target.Added);

        take("[F]");
        inner.Resolve();
        outer.Resolve();

        Assert.Equal(["F", "D", "A", "B", "C", "E"], target.Added);

        void take(string text)
        {
            deferral.Take([.. text.Split(']', StringSplitOptions.RemoveEmptyEntries).Select(list => List(list + "]"))], target, TypeReading.Instance);
        }
    }

    [Theory]
    [InlineData("converts", false, true)]
    [InlineData("enum to number", false, false)]
    [InlineData("constant", false, true)]
    [InlineData("zero", true, true)]
    [InlineData("zero", false, false)]
    [InlineData("negated zero", true, true)]
    [InlineData("folded zero", true, true)]
    [InlineData("zero character", true, false)]
    [InlineData("nothing", true, false)]
    public void AValueReachesASlotByConversionConstantOrAnEnumsZero(string value, bool isEnumSlot, bool reaches)
    {
        var facts = new Facts();
        var flags = HandBuiltModel.Enum("Access", facts.Number);
        IMistType slot = isEnumSlot ? flags : facts.Number;
        IMistType type = value == "enum to number" ? flags : facts.Number;
        facts.Converting = value is "converts" or "enum to number";
        facts.Fitting = value == "constant";
        facts.ZeroLiteral = value switch { "zero" or "negated zero" => true, "zero character" => false, _ => null };
        facts.FoldedZero = value is "folded zero" or "zero character";
        var bound = HandBuiltModel.Literal(type);
        facts.Operand = value == "negated zero" ? HandBuiltModel.Literal(type) : null;

        Assert.Equal(reaches, Targeting(facts).Reaches(bound, slot));
    }

    [Theory]
    [InlineData("failed type", 1, 0, null)]
    [InlineData("failed argument", 1, 1, null)]
    [InlineData("nothing to choose", 0, 0, null)]
    [InlineData("no constructor", 0, 1, "ranked 0, refused 0")]
    [InlineData("wrong count", 1, 1, "ranked 0, refused 1")]
    [InlineData("chosen", 1, 0, "ranked 1")]
    public void OnlyAnUnreportedApplicationIsRankedAndARefusalNamesEveryReachableConstructor(string shape, int constructors, int arguments, string? ranked)
    {
        var facts = new Facts { IsFailed = shape == "failed type" };
        facts.Declare([.. Enumerable.Repeat(0, constructors).Select(_ => Array.Empty<IMistType>())]);
        facts.DeclareProtected();
        var ranking = new Ranking();
        var bound = shape == "failed argument" ? (IFailureValue)new ErrorExpression(HandBuiltModel.Node()) : HandBuiltModel.Literal(facts.Number);

        Targeting(facts).Select([.. Enumerable.Repeat(bound, arguments)], ranking);

        Assert.Equal(ranked, ranking.Steps.Count == 0 ? null : string.Join(", ", ranking.Steps));
    }

    [Theory]
    [InlineData("flags", true)]
    [InlineData("flags, number", true)]
    [InlineData("flags, array", false)]
    [InlineData("flags, other", false)]
    [InlineData("array, flags", false)]
    public void ALiteralIsFlagsOnlyWhereNoSlotTakesAnArrayAndTheEnumsAgree(string slots, bool isFlags)
    {
        var facts = new Facts();
        var flags = HandBuiltModel.Enum("Access", facts.Number);
        flags.IsFlags = true;
        var other = HandBuiltModel.Enum("Share", facts.Number);
        other.IsFlags = true;
        facts.Declare([.. slots.Split(", ").Select(slot => new IMistType[]
        {
            slot switch { "flags" => flags, "other" => other, "array" => facts.Array, _ => facts.Number },
        })]);
        var literal = Assert.IsType<RegularExpressionAttributeExpressionNode>(
            Assert.IsType<PositionalAttributeArgumentAttributeArgumentNode>(Written("[Mark([1])]").Arguments!.ArgList!.AttributeArgument).Value).Expr;

        var targets = Targeting(facts).Positional([new AttributeArgument(literal, null)]);

        Assert.Same(isFlags ? flags : null, Assert.Single(targets));
    }

    private static AttributeTargeting Targeting(Facts facts)
    {
        return new AttributeTargeting(facts, BoundFailureView.Provenance, TypeReading.Instance);
    }

    private static TypeResult? Shape(string shape)
    {
        var plain = HandBuiltModel.Class("Mark");
        switch(shape)
        {
            case "attribute":
                return new TypeResult(HandBuiltModel.Class("Mark", HandBuiltModel.Class("Middle", Root)));
            case "plain":
                return new TypeResult(plain);
            case "cycle":
                plain.BaseType = HandBuiltModel.Class("Other", plain);
                return new TypeResult(plain);
            case "alias":
                return new TypeResult(new TypeAlias("Mark<>", "Probe", new Scope(null), null, null!) { AliasedType = Root });
            case "value":
                return new TypeResult(Root, null, false, new TypeParameter("N", 0, new Scope(null), null) { IsDependent = true });
            default:
                return null;
        }
    }

    private static AttributeListNode List(string text)
    {
        return ParsedSyntax.Parse(text, MistParser.WithPositions.ParseAttributeList);
    }

    private static AttributeNode Written(string text)
    {
        return List(text).Attribute;
    }

    private sealed class Names : IAttributeNames
    {
        public Dictionary<string, TypeResult?> Declared { get; } = [];

        public List<string> Asked { get; } = [];

        public TypeResult? Probe(string name)
        {
            Asked.Add(name);
            return Declared.GetValueOrDefault(name);
        }
    }

    private sealed class Types(Names names) : IAttributeTypes
    {
        private readonly ClassType closed = HandBuiltModel.Class("Closed");

        public List<string> Steps { get; } = [];

        public bool Open { get; set; }

        public IMistType Failed => ErrorType.Instance;

        public TypeResult? Probe(string name)
        {
            return names.Probe(name);
        }

        public IMistType Unresolved(string name)
        {
            return Step($"unresolved {name}");
        }

        public void Record(IMistType definition)
        {
            _ = Step("record");
        }

        public IMistType Expand(ITypeAlias alias)
        {
            return Step("expand");
        }

        public IMistType Construct(IMistType definition, TypeArgumentListNode arguments)
        {
            return Step("construct");
        }

        public bool RefuseOpen(IMistType found)
        {
            _ = Step("open");
            return Open;
        }

        private ClassType Step(string step)
        {
            Steps.Add(step);
            return closed;
        }
    }

    private sealed class Target(Names names) : IAttributeTarget
    {
        public List<string> Added { get; } = [];

        public TypeResult? Probe(string name)
        {
            return names.Probe(name);
        }

        public void Add(AttributeNode node, IMistType? verified)
        {
            Added.Add(node.Name.IDENTIFIER.Lexeme);
        }
    }

    private sealed class Ranking : IAttributeRanking
    {
        public List<string> Steps { get; } = [];

        public bool Select(IReadOnlyList<IConstructor> matching)
        {
            Steps.Add($"ranked {matching.Count}");
            return matching.Count > 0;
        }

        public void Refuse(IReadOnlyList<IConstructor> accessible)
        {
            Steps.Add($"refused {accessible.Count}");
        }
    }

    private sealed class Facts : IAttributeFacts
    {
        private readonly Dictionary<IConstructor, Signature> signatures = [];

        public ClassType Number { get; } = HandBuiltModel.Class("Number");

        public ClassType Array { get; } = HandBuiltModel.Class("Array");

        public bool IsFailed { get; init; }

        public bool Converting { get; set; }

        public bool Fitting { get; set; }

        public bool? ZeroLiteral { get; set; }

        public bool FoldedZero { get; set; }

        public IFailureValue? Operand { get; set; }

        public void Declare(params IMistType[][] constructors)
        {
            foreach(var slots in constructors)
            {
                signatures.Add(new Constructor("Mark", Number, [], default), new Signature(slots));
            }
        }

        public void DeclareProtected()
        {
            signatures.Add(
                new Constructor("Mark", Number, [], new MemberModifiers { Accessibility = Accessibility.Protected }) { DeclaringType = Number }, new Signature([]));
        }

        public IReadOnlyList<IConstructor> Constructors()
        {
            return [.. signatures.Keys];
        }

        public IAttributeSignature Signature(IConstructor candidate)
        {
            return signatures[candidate];
        }

        public bool Admits(IConstructor candidate, IMistType declaring)
        {
            return true;
        }

        public bool RefusesCreation(IConstructor candidate, IMistType declaring)
        {
            return true;
        }

        public LookupResult Member(string name)
        {
            return new NotFoundResult();
        }

        public IMistType Closed(LookupResult member, IMistType declared)
        {
            return declared;
        }

        public ArrayLiteralExpressionPrimaryNode? Literal(ExpressionNode written)
        {
            return null;
        }

        public IEnumType? Flags(IMistType slot)
        {
            return slot as EnumType;
        }

        public bool TakesFlagsLiteral(IMistType slot)
        {
            return slot is EnumType;
        }

        public bool TakesLiteral(IMistType slot)
        {
            return slot is EnumType || slot == Array;
        }

        public IFailureValue? Trial(ExpressionNode literal, IMistType? target)
        {
            return HandBuiltModel.Literal(target ?? Array);
        }

        public bool HoldsForeignElement(IFailureValue bound)
        {
            return false;
        }

        public IFailureValue Constant(IFailureValue argument)
        {
            return argument;
        }

        public IMistType Underlying(IMistType subject)
        {
            return subject;
        }

        public bool Converts(IMistType from, IMistType to)
        {
            return Converting;
        }

        public bool Implicit(IMistType from, IMistType to)
        {
            return from == to;
        }

        public bool ConstantFits(IFailureValue constant, IMistType from, IMistType to)
        {
            return Fitting;
        }

        public bool IsNumeric(IMistType subject)
        {
            return subject == Number;
        }

        public bool? IsZeroLiteral(IFailureValue value)
        {
            return Operand is null || value == Operand ? ZeroLiteral : null;
        }

        public IFailureValue? Negated(IFailureValue value)
        {
            return value == Operand ? null : Operand;
        }

        public bool FoldsToZero(IFailureValue value)
        {
            return FoldedZero;
        }
    }

    private sealed class Signature(IMistType[] slots) : IAttributeSignature
    {
        public bool HasFlattened => false;

        public int ParameterCount => slots.Length;

        public bool Accepts(int count)
        {
            return count == slots.Length;
        }

        public IMistType Whole(int count, int index)
        {
            return slots[index];
        }

        public IMistType? Element(int count, int index)
        {
            return null;
        }
    }
}