// PurityJudge.ChainedOf names the Implicit_Constructor of a base that declares no constructor by the base type itself.
// A defaultable base's Field_Initializers are pure expressions (defaultability Requirement 6.1), so a pure constructor
// may chain to it. Nothing holds those of a base over an intrinsic base pure (defaultability Requirement 9.8), so one
// that keeps no pure promise makes the chain a refused call.
//
// A method that is pure only while its receiver is frozen is admitted on a frozen receiver in a pure scope but not in a
// local one, which may not read a frozen input's state (purity Requirement 5.2). The refusal says what the call would
// need (purity Requirement 10.2), so it never tells a local scope that a frozen receiver would do.

using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AGenericCallRequiresTheInputBoundAtTheCall(bool declaresInput)
    {
        var host = HandBuiltModel.Class("Host");
        var input = new TypeParameter("T", 0, new Scope(null), null);
        var callee = new Method("Get", input, [], Pure with { IsStatic = true }) { DeclaringType = host };
        callee.TypeParametersList.Add(input);
        callee.ContextBindingsList.Add(new ContextBinding(input, "x"));

        var call = new InvocationExpression(
            HandBuiltModel.Node(37), new MethodReferenceExpression(HandBuiltModel.Node(), callee), [], integer, callee, [])
        {
            ContextTypes = [integer],
        };
        var caller = new Method("Read", integer, [], Pure with { IsStatic = true })
        {
            DeclaringType = host,
            Body = HandBuiltModel.Block(new ReturnStatement(call, integer)),
        };
        if(declaresInput)
        {
            caller.ContextBindingsList.Add(new ContextBinding(integer, "n"));
        }

        host.MethodsList.AddRange([callee, caller]);
        var findings = model.Analyze(new PurityAnalyzer(), caller.Body, [host], host, caller);

        if(declaresInput)
        {
            Assert.Empty(findings);
            return;
        }

        var finding = Assert.Single(findings);
        Assert.Equal("MIST0138", finding.Number.Value);
        Assert.Contains($"the ambient '{TypeDisplay.Mist(integer)}' through 'Get'", finding.Message, StringComparison.Ordinal);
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