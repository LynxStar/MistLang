using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// <c>Vault</c> absorbs the members of <c>Account</c>, whose bodies reach what is private to <c>Account</c>
/// (specs/struct-inheritance 3.4).
/// </summary>
[Trait("Tier", "2")]
public sealed class AbsorbedReachTests
{
    private readonly HandBuiltModel model = new();
    private readonly StructType account = HandBuiltModel.Struct("Account");
    private readonly StructType vault = HandBuiltModel.Struct("Vault");
    private readonly Method seed;
    private readonly Field hidden;

    public AbsorbedReachTests()
    {
        vault.BaseType = account;
        seed = Method("Seed", new MemberModifiers { Accessibility = Accessibility.Private, IsStatic = true }, HandBuiltModel.Literal(Integer, 6L));
        hidden = new Field("hidden", Integer, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Private }) { DeclaringType = account };
        account.FieldsList.Add(hidden);
    }

    private ClassType Integer => model.Type("Int32");

    [Fact]
    public void AnAbsorbedMethod_CallsAPrivateStaticOfItsOwnStructThroughAnAccessor()
    {
        _ = Method("Read", DeclarationFragments.Public, Seed());

        Assert.Contains("return Account.Seed();", Emit(account), StringComparison.Ordinal);
        var text = Emit(vault);
        Assert.Contains("return __Absorbed_Probe_Account_Seed(default);", text, StringComparison.Ordinal);
        Assert.Contains("extern int __Absorbed_Probe_Account_Seed(", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAbsorbedFieldInitializer_CallsAPrivateStaticOfItsOwnStructThroughAnAccessor()
    {
        account.FieldsList.Add(new Field("Level", Integer, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = account, Initializer = Seed() });

        Assert.Contains("int Level = __Absorbed_Probe_Account_Seed(default);", Emit(vault), StringComparison.Ordinal);
    }

    [Fact]
    public void AnAbsorbedConstructorBody_CallsAPrivateStaticOfItsOwnStructThroughAnAccessor()
    {
        account.ConstructorsList.Add(new Constructor("Account", account, [], DeclarationFragments.Public)
        {
            DeclaringType = account,
            Body = HandBuiltModel.Block(new ExpressionStatement(new AssignmentExpression(
                HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), hidden), Seed(), Integer))),
        });

        Assert.Contains("this.hidden = __Absorbed_Probe_Account_Seed(default);", Emit(vault), StringComparison.Ordinal);
    }

    [Fact]
    public void AnAbsorbedPropertyPattern_TestsAPrivateFieldOfAnotherAccountBesideThePattern()
    {
        var other = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("other", account));
        var three = new ComparisonPattern(HandBuiltModel.Node(), Integer, ComparisonKind.Equal, HandBuiltModel.Literal(Integer, 3L));
        var pattern = new PropertyPattern(HandBuiltModel.Node(), account, [PatternFragments.On(hidden, account, three)]);
        var test = new IsPatternExpression(HandBuiltModel.Node(), other, pattern, model.Type("Boolean"));
        _ = Method("Same", DeclarationFragments.Public, test);

        Assert.Contains("{ hidden: 3 }", Emit(account), StringComparison.Ordinal);
        var text = Emit(vault);
        Assert.DoesNotContain("hidden:", text, StringComparison.Ordinal);
        Assert.Contains("__Absorbed_Probe_Account_hidden(", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Accessibility.Private, Accessibility.Private, "return __Absorbed_Probe_Account_get_Item(other, __Absorbed_Probe_Account_get_Count(other) - 1);")]
    [InlineData(Accessibility.Public, Accessibility.Private, "return other[__Absorbed_Probe_Account_get_Count(other) - 1];")]
    [InlineData(Accessibility.Private, Accessibility.Public, "return __Absorbed_Probe_Account_get_Item(other, other.Count - 1);")]
    [InlineData(Accessibility.Public, Accessibility.Public, "return other[^1];")]
    public void AnAbsorbedFromEndIndex_CountsFromTheEndWhereCSharpRefusesTheIndexerOrTheCount(Accessibility item, Accessibility size, string expected)
    {
        var (indexer, count) = Counted(item, size);
        var fromEnd = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.FromEnd, HandBuiltModel.Literal(Integer, 1L), HandBuiltModel.Struct("Position"));
        _ = Method("Last", DeclarationFragments.Public, new IndexExpression(HandBuiltModel.Node(), Other(), fromEnd, Integer)
        {
            Indexer = indexer,
            FromEnd = new CountedIndexer(indexer, Integer, count),
        });

        Assert.Contains("return other[^1];", Emit(account), StringComparison.Ordinal);
        Assert.Contains(expected, Emit(vault), StringComparison.Ordinal);
    }

    [Fact]
    public void AnAbsorbedListPattern_ReadsAPrivateCountAndIndexerBesideThePattern()
    {
        var (indexer, count) = Counted(Accessibility.Private, Accessibility.Private);
        var list = new ListPattern(HandBuiltModel.Node(), [new ListPatternElement(Equal(3L), IsSlice: false, Integer)], account)
        {
            Reads = new CountedIndexer(indexer, Integer, count),
            Indexer = indexer,
            CountMember = new PropertyResult(count, account, []),
        };
        _ = Method("Single", DeclarationFragments.Public, new IsPatternExpression(HandBuiltModel.Node(), Other(), list, model.Type("Boolean")));

        Assert.Contains("return other is [3];", Emit(account), StringComparison.Ordinal);
        var text = Emit(vault);
        Assert.DoesNotContain("[3]", text, StringComparison.Ordinal);
        Assert.Matches(@"__Absorbed_Probe_Account_get_Count\((\w+)\) is var (\w+) && \2 == 1 && .*__Absorbed_Probe_Account_get_Item\(\1, 0\)", text);
    }

    [Fact]
    public void AnAbsorbedPattern_ReadsAPrivatePropertyOnceHoweverManyAlternativesTestIt()
    {
        var level = new Property("Level", Integer, new MemberModifiers { Accessibility = Accessibility.Private })
        {
            DeclaringType = account,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(Integer, 5L), Integer)) },
        };
        account.PropertiesList.Add(level);
        var either = new DisjunctionPattern(HandBuiltModel.Node(), account, [.. new[] { 1L, 5L }.Select(value => PatternFragments.Members(account, null, PatternFragments.On(level, account, Equal(value))))]);
        _ = Method("Either", DeclarationFragments.Public, new IsPatternExpression(HandBuiltModel.Node(), Other(), either, model.Type("Boolean")));

        var text = Emit(vault);

        Assert.Matches(@"(\w+) = __Absorbed_Probe_Account_get_Level\(\w+\) : \1\)", text);
    }

    [Fact]
    public void AnAbsorbedBodyThatReachesOnlyItsOwnCopies_IsWrittenAsItsStructWritesIt()
    {
        _ = Method("Peek", DeclarationFragments.Public, new FieldReferenceExpression(HandBuiltModel.Node(), hidden));

        Assert.Contains("return this.hidden;", Emit(account), StringComparison.Ordinal);
        var text = Emit(vault);
        Assert.Contains("return this.hidden;", text, StringComparison.Ordinal);
        Assert.DoesNotContain("__Absorbed", text, StringComparison.Ordinal);
    }

    private (Indexer Indexer, Property Count) Counted(Accessibility item, Accessibility size)
    {
        var body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(Integer, 4L), Integer));
        var indexer = new Indexer(Integer, [new Parameter("at", Integer)], new MemberModifiers { Accessibility = item })
        {
            DeclaringType = account,
            Getter = new PropertyAccessor { Body = body },
        };
        var count = new Property("Count", Integer, new MemberModifiers { Accessibility = size }) { DeclaringType = account, Getter = new PropertyAccessor { Body = body } };
        account.IndexersList.Add(indexer);
        account.PropertiesList.Add(count);
        return (indexer, count);
    }

    private LocalReferenceExpression Other()
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("other", account));
    }

    private ComparisonPattern Equal(long value)
    {
        return new ComparisonPattern(HandBuiltModel.Node(), Integer, ComparisonKind.Equal, HandBuiltModel.Literal(Integer, value));
    }

    private InvocationExpression Seed()
    {
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), account), "Seed", Integer);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [], Integer, seed, null);
    }

    private Method Method(string name, MemberModifiers modifiers, Expression result)
    {
        var method = new Method(name, result.Type, [], modifiers)
        {
            DeclaringType = account,
            Body = HandBuiltModel.Block(new ReturnStatement(result, result.Type)),
        };
        account.MethodsList.Add(method);
        return method;
    }

    private string Emit(StructType type)
    {
        var (writer, diagnostics, anyEmitted) = (new CSharpWriter(), new DiagnosticBag(), false);
        TypeEmitter.Emit(type, ConstraintClosureMap.Build(model.Model, diagnostics), model.Model.VariadicUses, writer, diagnostics, ref anyEmitted);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}