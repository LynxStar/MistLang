using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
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
public sealed class PurityOwnedTypeTests
{
    private const string CallsImpure = "MIST0139";
    private const string ReadsMutable = "MIST0138";
    private const string StoresUnowned = "MIST0141";

    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    private readonly HandBuiltModel model = new();
    private readonly ClassType integer;
    private readonly ClassType unit;
    private readonly ClassType hoard = HandBuiltModel.OwnedClass("Hoard");
    private readonly ClassType globals = HandBuiltModel.Class("Globals");

    public PurityOwnedTypeTests()
    {
        integer = model.Type("Int32");
        integer.Modifiers = new MemberModifiers { IsReadonly = true, IsIntrinsic = true };
        unit = model.Type("Void");
        unit.Modifiers = new MemberModifiers { IsReadonly = true, IsIntrinsic = true };
        hoard.FieldsList.Add(new Field("Count", integer, OwnershipKind.Unrestricted, Public) { DeclaringType = hoard });
    }

    // local void M(borrowed Hoard other) { Slot = other; } on Heir, whose base is the owned Root or the plain Root.
    [Theory]
    [InlineData(true, StoresUnowned)]
    [InlineData(false, null)]
    public void AFieldOfAClassWhoseBaseIsOwnedIsAnOwningSlot(bool ownedBase, string? expected)
    {
        var root = ownedBase ? HandBuiltModel.OwnedClass("Root") : HandBuiltModel.Class("Root");
        var heir = HandBuiltModel.Class("Heir", root);
        var slot = new Field("Slot", hoard, OwnershipKind.Unrestricted, Public) { DeclaringType = heir };
        heir.FieldsList.Add(slot);
        var other = Input("other", hoard, OwnershipKind.Borrowed);
        var store = new AssignmentExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), slot), Ref(other), hoard);
        var m = new Method("M", unit, [other.Parameter!], Public with { IsLocal = true })
        {
            DeclaringType = heir,
            Body = HandBuiltModel.Block(new ExpressionStatement(store)),
        };
        heir.MethodsList.Add(m);

        Assert.Equal(expected, Single(model.Analyze(new PurityAnalyzer(), m.Body, [root, heir, hoard], heir, m)));
    }

    [Theory]
    [InlineData(true, CallsImpure)]
    [InlineData(false, null)]
    public void AFrozenTierMethodAsksForAFrozenReceiverOnlyOnAnOwnedType(bool owned, string? expected)
    {
        var store = owned ? HandBuiltModel.OwnedClass("Store") : HandBuiltModel.Class("Store");
        var level = new Field("Level", integer, OwnershipKind.Unrestricted, Public) { DeclaringType = store };
        store.FieldsList.Add(level);
        var peek = new Method("Peek", integer, [], Public with { IsPure = true, IsReadonly = true })
        {
            DeclaringType = store,
            DeclaredThisTier = ThisTier.Frozen,
            Body = HandBuiltModel.Block(new ReturnStatement(new FieldReferenceExpression(HandBuiltModel.Node(), level), integer)),
        };
        store.MethodsList.Add(peek);
        var held = new Field("Store", store, OwnershipKind.Unrestricted, Public with { IsStatic = true, IsReadonly = true }) { DeclaringType = globals };
        globals.FieldsList.Add(held);
        var receiver = new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), globals), held.Name, store, member: new FieldResult(held, globals, []));
        var call = new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), receiver, peek.Name, integer), [], integer, peek, []);
        var m = new Method("M", integer, [], Public with { IsStatic = true, IsPure = true, IsReadonly = true })
        {
            DeclaringType = globals,
            Body = HandBuiltModel.Block(new ReturnStatement(call, integer)),
        };
        globals.MethodsList.Add(m);

        var findings = model.Analyze(new PurityAnalyzer(), m.Body, [store, globals], globals, m);

        Assert.Equal(expected, Single(findings));
        Assert.All(findings, finding => Assert.Contains("only while its receiver is frozen", finding.Message, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, ReadsMutable)]
    public void APureBodyUsesItsPublishedReceiverLevel(bool frozen, string? expected)
    {
        var peek = new Method("Peek", integer, [], Public)
        {
            DeclaringType = hoard,
            DeclaredThisTier = ThisTier.Frozen,
        };
        Expression result = frozen
            ? new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), peek), [], integer, peek, [])
            : new FieldReferenceExpression(HandBuiltModel.Node(), Assert.Single(hoard.FieldsList));
        var method = new Method("Read", integer, [], Public with { IsPure = true })
        {
            DeclaringType = hoard,
            Body = HandBuiltModel.Block(new ReturnStatement(result, integer)),
        };
        var signatures = new Signatures(new Dictionary<object, MemberSignature>
        {
            [method] = MemberSignature.Nothing with { Level = frozen ? ThisTier.Frozen : ThisTier.ReadonlyRef },
            [peek] = MemberSignature.Nothing with { Level = ThisTier.Frozen },
        }, new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>());
        var origins = new Origins(method.Body, method, ScopeKind.Pure, signatures: signatures);
        var findings = PurityJudge.Judge(method.Body, ScopeKind.Pure, ScopeDescription.Of(ScopeKind.Pure, method), origins,
            _ => new Promise(Readonly: true, Local: true, Pure: false)).ToList();

        Assert.Equal(expected, findings.Count == 0 ? null : Assert.Single(findings).Descriptor.Number.Value);
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, CallsImpure)]
    public void BorrowedReceiverMayCallAnInferredFrozenMemberThatReadsStableStorage(bool stable, string? expected)
    {
        var field = new Field("Seed", integer, OwnershipKind.Unrestricted, Public with { IsReadonly = stable }) { DeclaringType = hoard };
        var held = new LocalVariable("held", hoard) { Ownership = OwnershipKind.Frozen };
        var peek = new Method("Peek", integer, [], Public with { IsPure = true })
        {
            DeclaringType = hoard,
            Body = HandBuiltModel.Block(
                new LocalDeclarationStatement(held, new ThisExpression(HandBuiltModel.Node(), hoard)),
                new ReturnStatement(new MemberAccessExpression(HandBuiltModel.Node(), Ref(held), field.Name, integer, member: new FieldResult(field, hoard, [])), integer)),
        };
        var twice = new Method("Twice", integer, [], Public with { IsPure = true })
        {
            DeclaringType = hoard,
            Body = HandBuiltModel.Block(new ReturnStatement(
                new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), peek), [], integer, peek, []), integer)),
        };
        var signatures = new Signatures(new Dictionary<object, MemberSignature>
        {
            [peek] = MemberSignature.Nothing with { Level = ThisTier.Frozen },
            [twice] = MemberSignature.Nothing with { Level = ThisTier.Frozen },
        }, new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>());
        var inference = new PurityInference(new AnalysisScope([hoard],
            [new SourceRoot(peek.Body, hoard, MistAssembly.Synthetic, peek), new SourceRoot(twice.Body, hoard, MistAssembly.Synthetic, twice)], [], []),
            model.Interner, signatures: signatures);
        var borrowed = Input("borrowed", hoard, OwnershipKind.Borrowed);
        var access = new MemberAccessExpression(HandBuiltModel.Node(), Ref(borrowed), twice.Name, integer);
        var call = new InvocationExpression(HandBuiltModel.Node(), access, [], integer, twice, []);
        var caller = HandBuiltModel.Block(new ReturnStatement(call, integer));
        var origins = new Origins(caller, null, ScopeKind.Pure, signatures: signatures);
        var findings = PurityJudge.Judge(caller, ScopeKind.Pure, ScopeDescription.Of(ScopeKind.Pure, twice), origins, inference.Of).ToList();

        Assert.Equal(expected, findings.Count == 0 ? null : Assert.Single(findings).Descriptor.Number.Value);
    }

    private static string? Single(IReadOnlyList<Diagnostic> findings)
    {
        return findings.Count == 0 ? null : Assert.Single(findings).Number.Value;
    }

    private static LocalVariable Input(string name, ClassType type, OwnershipKind ownership)
    {
        return new LocalVariable(name, type) { Ownership = ownership, Parameter = new Parameter(name, type, new ParameterModifier(false, false, ownership)) };
    }

    private static LocalReferenceExpression Ref(LocalVariable local)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }
}