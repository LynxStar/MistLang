// Tier 2 (Functional): call decisions of PurityJudge.Calls over hand-built bodies, judged through PurityAnalyzer.
//
// A pure constructor that declares no chain, over a base class that declares no constructor, chains to the base's
// Implicit_Constructor (defaultability Requirement 4.1), which PurityJudge.ChainedOf names by the base type itself.
// A base over a Mist base is defaultable (defaultability Requirement 3.2), so its Field_Initializers are pure
// expressions (defaultability Requirement 6.1) and the chain runs nothing a pure scope may not call (purity
// Requirement 6.3). A base over an intrinsic base is a valid Non_Defaultable_Type (defaultability Requirement 9.8):
// nothing holds its Field_Initializers pure, the chain runs them, and an unmarked one makes the chain a call the pure
// constructor may not make, refused naming the base it chains to (purity Requirements 10.1 and 10.2).
//
// A method that is pure only while its receiver is frozen keeps the promise of a local readonly member: the judge
// table admits it on an Own or Frozen receiver in a pure scope, and only on an Own one in a local or local readonly
// scope, where a frozen input's state may not be read (purity Requirement 5.2). Requirement 10.2 has the refusal say
// what the call would need, so a local scope is never told that a frozen receiver would do.

using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PurityJudgeCallDecisionTests
{
    private const string CallsImpure = "MIST0139";

    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };
    private static readonly MemberModifiers Pure = Public with { IsPure = true, IsReadonly = true };
    private static readonly MemberModifiers Local = Public with { IsLocal = true };
    private static readonly MemberModifiers LocalReadonly = Local with { IsReadonly = true };

    private readonly HandBuiltModel model = new();
    private readonly ClassType integer;

    public PurityJudgeCallDecisionTests()
    {
        integer = model.Type("Int32");
        integer.Modifiers = new MemberModifiers { IsReadonly = true, IsIntrinsic = true };
    }

    [Fact]
    public void APureConstructorChainingToABaseWithNoDeclaredConstructor_IsAdmitted()
    {
        var root = HandBuiltModel.Class("Base");
        root.FieldsList.Add(new Field("Stamp", integer, OwnershipKind.Unrestricted, Public)
        {
            DeclaringType = root,
            Initializer = HandBuiltModel.Literal(integer, 1L),
        });
        var derived = HandBuiltModel.Class("Derived", root);
        var constructor = new Constructor("Derived", derived, [], Pure)
        {
            DeclaringType = derived,
            DeclarationNode = HandBuiltModel.Node(37),
            Body = HandBuiltModel.Block(),
        };
        derived.ConstructorsList.Add(constructor);

        var findings = model.Analyze(new PurityAnalyzer(), constructor.Body, [], derived, constructor);

        Assert.Same(root, PurityJudge.ChainedOf(constructor));
        Assert.True(findings.Count == 0, string.Join("; ", findings.Select(finding => finding.Message)));
    }

    [Fact]
    public void APureConstructorChainingToANonDefaultableBaseWithNoDeclaredConstructor_IsRefusedNamingTheBase()
    {
        var clr = HandBuiltModel.Class("Clr");
        clr.Modifiers = new MemberModifiers { IsIntrinsic = true };
        var tick = new Method("Tick", integer, [], new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true, IsIntrinsic = true })
        {
            DeclaringType = clr,
        };
        clr.MethodsList.Add(tick);
        var root = HandBuiltModel.Class("Base", clr);
        root.FieldsList.Add(new Field("Stamp", integer, OwnershipKind.Unrestricted, Public)
        {
            DeclaringType = root,
            Initializer = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), tick), [], integer, tick, []),
        });
        var derived = HandBuiltModel.Class("Derived", root);
        var constructor = new Constructor("Derived", derived, [], Pure)
        {
            DeclaringType = derived,
            DeclarationNode = HandBuiltModel.Node(37),
            Body = HandBuiltModel.Block(),
        };
        derived.ConstructorsList.Add(constructor);

        var finding = Assert.Single(model.Analyze(new PurityAnalyzer(), constructor.Body, [], derived, constructor));

        Assert.Same(root, PurityJudge.ChainedOf(constructor));
        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Contains("chain to the constructor of 'Base'", finding.Message, StringComparison.Ordinal);
        Assert.Equal(37, Assert.IsType<SourceRange>(finding.Location).Offset);
    }

    [Theory]
    [InlineData("pure", OwnershipKind.Unrestricted, "; an owned or frozen receiver would be needed")]
    [InlineData("local", OwnershipKind.Frozen, "; an owned receiver would be needed")]
    [InlineData("local readonly", OwnershipKind.Frozen, "; an owned receiver would be needed")]
    public void AFrozenReceiverCallRefusalNamesTheReceiverTheScopeKindNeeds(string scope, OwnershipKind receiver, string needed)
    {
        var store = HandBuiltModel.OwnedClass("Store");
        var level = new Field("Level", integer, OwnershipKind.Unrestricted, Public) { DeclaringType = store };
        store.FieldsList.Add(level);
        var peek = new Method("Peek", integer, [], Pure)
        {
            DeclaringType = store,
            DeclaredThisTier = ThisTier.Frozen,
            Body = HandBuiltModel.Block(new ReturnStatement(new FieldReferenceExpression(HandBuiltModel.Node(), level), integer)),
        };
        store.MethodsList.Add(peek);
        var host = HandBuiltModel.Class("Host");
        var s = new LocalVariable("s", store)
        {
            Ownership = receiver,
            Parameter = new Parameter("s", store, new ParameterModifier(false, false, receiver)),
        };
        var call = new InvocationExpression(
            HandBuiltModel.Node(37), new MemberAccessExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), s), peek.Name, integer),
            [], integer, peek, []);
        var modifiers = scope switch
        {
            "pure" => Pure,
            "local" => Local,
            _ => LocalReadonly,
        };
        var m = new Method("M", integer, [s.Parameter], modifiers)
        {
            DeclaringType = host,
            Body = HandBuiltModel.Block(new ReturnStatement(call, integer)),
        };
        host.MethodsList.Add(m);

        var finding = Assert.Single(model.Analyze(new PurityAnalyzer(), m.Body, [store, host], host, m));

        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Contains("only while its receiver is frozen", finding.Message, StringComparison.Ordinal);
        Assert.EndsWith(needed, finding.Message.TrimEnd('.'), StringComparison.Ordinal);
    }
}