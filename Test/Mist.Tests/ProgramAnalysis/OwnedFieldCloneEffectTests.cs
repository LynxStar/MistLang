using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class OwnedFieldCloneEffectTests
{
    private readonly HandBuiltModel model = new();

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void PurityJudgesTheCloneOfAnOwnedSlot(bool tuple, bool pureClone)
    {
        var (caller, clone) = Copy(tuple, pureClone, new MemberModifiers { IsPure = true });
        var body = caller.Body!;
        var findings = PurityJudge.Judge(body, ScopeKind.Pure, ScopeDescription.Of(ScopeKind.Pure, caller),
            new Origins(new FlowGraphs(), body, caller, ScopeKind.Pure), member => ReferenceEquals(member, clone) ? Promise.Declared(clone.Modifiers) : Promise.None);

        if(pureClone)
        {
            Assert.Empty(findings);
            return;
        }

        var finding = Assert.Single(findings);
        Assert.Same(ProgramAnalysisDiagnostics.PureScopeCallsImpure, finding.Descriptor);
        Assert.Same(Assert.IsType<LocalDeclarationStatement>(Assert.Single(body.Statements)).Initializer!.Node, finding.At);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadonlyScopeJudgesTheCloneOfAnOwnedField(bool pureClone)
    {
        var (caller, _) = Copy(tuple: false, pureClone, new MemberModifiers { IsReadonly = true });

        var diagnostics = model.Analyze(new ReadonlyAnalyzer(), caller.Body, member: caller);

        if(pureClone)
        {
            Assert.Empty(diagnostics);
            return;
        }

        var diagnostic = Assert.Single(diagnostics);
        Assert.Same(ProgramAnalysisDiagnostics.ReadonlyContextCallsMutable, diagnostic.Descriptor);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadonlyInferenceFollowsTheOwnedSlotClone(bool pureClone)
    {
        var (caller, clone) = Copy(tuple: true, pureClone, default);
        var constructors = ConstructorSignatures.Publish(new FlowGraphs(), [clone.DeclaringType!], []);

        Assert.Equal(pureClone, new ReadonlyInference(new FlowGraphs(), constructors: constructors).IsReadonly(caller));
    }

    private (Method Caller, Method Clone) Copy(bool tuple, bool pureClone, MemberModifiers modifiers)
    {
        var integer = model.Type("Int32");
        var payload = HandBuiltModel.OwnedClass("Payload");
        var hits = new Field("Hits", integer, default, new MemberModifiers { IsStatic = true }) { DeclaringType = payload };
        var returned = new ReturnStatement(new NewExpression(HandBuiltModel.Node(), payload, [], null, [], []), payload);
        var write = new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(),
            new FieldReferenceExpression(HandBuiltModel.Node(), hits), HandBuiltModel.Literal(integer, 1L), integer));
        var clone = new Method("Clone", payload, [], new MemberModifiers { IsPure = pureClone, IsOwned = true })
        {
            DeclaringType = payload,
            DeclaredThisTier = ThisTier.ReadonlyRef,
            Body = pureClone ? HandBuiltModel.Block(returned) : HandBuiltModel.Block(write, returned),
        };
        payload.FieldsList.Add(hits);
        payload.MethodsList.Add(clone);

        var structure = UsesFragments.Struct("Record", new MemberModifiers { IsOwned = true });
        structure.FieldsList.Add(new Field("Own", payload, OwnershipKind.Owned, default) { DeclaringType = structure });
        IMistType sourceType = tuple
            ? model.Interner.GetOrCreateTupleType([model.Interner.GetOrCreateTupleType([payload, integer]), integer])
            : HandBuiltModel.Refined(structure, "Selected");
        var source = CheckFragments.Lent("source", "borrowed", sourceType);
        var copy = new CloneExpression(HandBuiltModel.Node(37), new LocalReferenceExpression(HandBuiltModel.Node(37), source), copiesOwnedFields: true);
        var kept = new LocalVariable("kept", sourceType) { Ownership = OwnershipKind.Owned };
        var caller = new Method("Keep", model.Type("Void"), [source.Parameter!], modifiers)
        {
            DeclaringType = HandBuiltModel.Struct("Caller"),
            Body = HandBuiltModel.Block(new LocalDeclarationStatement(kept, copy)),
        };

        return (caller, clone);
    }
}