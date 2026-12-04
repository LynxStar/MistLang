using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class InstalledIdentityTests
{
    private readonly LifetimeFragments f = new();

    public static TheoryData<string, SubstructuralDiscipline> Shapes => new()
    {
        { "class", SubstructuralDiscipline.Linear },
        { "struct", SubstructuralDiscipline.Linear },
        { "class", SubstructuralDiscipline.Affine },
        { "struct", SubstructuralDiscipline.Affine },
    };

    private IMistType Type(string shape, SubstructuralDiscipline discipline)
    {
        return f.DisciplinedValue(shape, discipline);
    }

    private IReadOnlyList<Diagnostic> Analyze(Block body, Method? member = null)
    {
        return f.Model.Analyze(new OwnershipCheckAnalyzer(), body, [f.Token, f.Sink], member?.DeclaringType, member);
    }

    private IfStatement Alias(LocalVariable source, LocalVariable alias, params Statement[] statements)
    {
        return new IfStatement(f.Is(Ref(source), alias), HandBuiltModel.Block(statements), null);
    }

    private Statement Consume(LocalVariable local, string action)
    {
        var sink = new Method("Consume", f.Void, [new Parameter("v", local.Type, new ParameterModifier(false, false, OwnershipKind.Owned))], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        return action switch
        {
            "return" => Return(Ref(local)),
            "move" => Run(f.Call(sink, Ref(local))),
            _ => Run(Drop(local)),
        };
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void TransitivePatternAliasesCannotConsumeTheInstalledValue(string shape, SubstructuralDiscipline discipline)
    {
        var r = f.Local("r", Type(shape, discipline));
        var a = f.Local("a", r.Type);
        var b = f.Local("b", r.Type);
        var body = HandBuiltModel.Block(Declare(r, Fresh(r.Type)), With(Ref(r), HandBuiltModel.Block(Alias(r, a, Alias(a, b, Run(Drop(b)))))));

        Assert.Equal("MIST0479", Assert.Single(Analyze(body)).Number.Value);
    }

    [Theory]
    [InlineData(OwnershipKind.Frozen, false)]
    [InlineData(OwnershipKind.Borrowed, false)]
    [InlineData(OwnershipKind.Unrestricted, true)]
    public void LoansAndTheirPatternAliasesCannotDropTheInstalledValue(OwnershipKind ownership, bool byRef)
    {
        var r = f.Local("r");
        var lease = new LocalVariable("lease", r.Type) { Ownership = ownership, IsRef = byRef, IsReadonly = byRef };
        var a = f.Local("a");
        var body = HandBuiltModel.Block(Declare(r, f.New(1)), With(Ref(r), HandBuiltModel.Block(
            Declare(lease, Ref(r)), Alias(lease, a, Run(Drop(a))))));

        Assert.Contains(Analyze(body), diagnostic => diagnostic.Number.Value == "MIST0231");
    }

    [Theory]
    [InlineData(OwnershipKind.Frozen, false)]
    [InlineData(OwnershipKind.Borrowed, false)]
    [InlineData(OwnershipKind.Unrestricted, true)]
    public void ALoanCanBeReadWithoutConsumingTheInstalledValue(OwnershipKind ownership, bool byRef)
    {
        var r = f.Local("r");
        var lease = new LocalVariable("lease", r.Type) { Ownership = ownership, IsRef = byRef, IsReadonly = byRef };
        var body = HandBuiltModel.Block(Declare(r, f.New(1)), With(Ref(r), HandBuiltModel.Block(
            Declare(lease, Ref(r)), Run(f.Call(f.Lend, Ref(lease))))));

        Assert.Empty(Analyze(body));
    }

    [Theory]
    [InlineData(OwnershipKind.Frozen, false)]
    [InlineData(OwnershipKind.Borrowed, false)]
    [InlineData(OwnershipKind.Unrestricted, true)]
    public void InstallingALoanProtectsItWithoutMakingItDeadAtPop(OwnershipKind ownership, bool byRef)
    {
        var tier = byRef ? "readonly ref" : ownership == OwnershipKind.Frozen ? "frozen" : "borrowed";
        var lease = CheckFragments.Lent("lease", tier, f.Token);
        var invalid = HandBuiltModel.Block(With(Ref(lease), HandBuiltModel.Block(Run(Drop(lease)))));
        var valid = HandBuiltModel.Block(With(Ref(lease), HandBuiltModel.Block(Run(f.Call(f.Lend, Ref(lease))))), Run(f.Call(f.Lend, Ref(lease))));

        Assert.Equal("MIST0479", Assert.Single(Analyze(invalid)).Number.Value);
        Assert.Empty(Analyze(valid));
    }

    [Fact]
    public void ASwitchPatternAliasUsesTheValueAtItsBindingStep()
    {
        var r = f.Local("r");
        var a = f.Local("a");
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), r.Type, a);
        var choice = new SwitchExpression(HandBuiltModel.Node(), Ref(r), [new SwitchArm(HandBuiltModel.Node(), pattern, null, Drop(a))], f.Void);
        var protectedBody = HandBuiltModel.Block(Declare(r, f.New(1)), With(Ref(r), HandBuiltModel.Block(Run(choice))));

        Assert.Equal("MIST0479", Assert.Single(Analyze(protectedBody)).Number.Value);
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void ASecondOwningInstallationOfTheSameValueIsRefused(string shape, SubstructuralDiscipline discipline)
    {
        var r = f.Local("r", Type(shape, discipline));
        var body = HandBuiltModel.Block(Declare(r, Fresh(r.Type)), With(Ref(r), HandBuiltModel.Block(With(Ref(r), HandBuiltModel.Block()))));

        Assert.Equal("MIST0479", Assert.Single(Analyze(body)).Number.Value);
    }

    [Fact]
    public void ASecondOwningInstallationOfANamedContextBindingIsRefused()
    {
        var named = new LocalVariable("named", f.Token) { IsContextBound = true };
        var body = HandBuiltModel.Block(With(f.New(1), HandBuiltModel.Block(With(Ref(named), HandBuiltModel.Block())), named));

        Assert.Equal("MIST0479", Assert.Single(Analyze(body)).Number.Value);
    }

    [Fact]
    public void AContextBindingOfAnExplicitLoanRemainsNonOwning()
    {
        var lease = f.Local("lease", ownership: OwnershipKind.Frozen);
        var named = new LocalVariable("named", f.Token) { IsContextBound = true };
        var owner = f.Local("owner");
        var body = HandBuiltModel.Block(Declare(owner, f.New(1)), Declare(lease, Ref(owner)),
            With(Ref(lease), HandBuiltModel.Block(With(Ref(named), HandBuiltModel.Block())), named));

        Assert.Empty(Analyze(body));
    }

    [Fact]
    public void AFreshHolderMayHaveAnIndependentNestedOwningScope()
    {
        var r = f.Local("r");
        var fresh = f.Local("fresh");
        var body = HandBuiltModel.Block(Declare(r, f.New(1)), With(Ref(r), HandBuiltModel.Block(
            Declare(fresh, f.New(2)), With(Ref(fresh), HandBuiltModel.Block()))));

        Assert.Empty(Analyze(body));
    }

    [Theory]
    [InlineData(OwnershipKind.Frozen, false)]
    [InlineData(OwnershipKind.Borrowed, false)]
    [InlineData(OwnershipKind.Unrestricted, true)]
    public void ANestedInstallationAllowsOnlyTheAccessItsLeaseGrants(OwnershipKind ownership, bool byRef)
    {
        var r = f.Local("r");
        var lease = new LocalVariable("lease", r.Type) { Ownership = ownership, IsRef = byRef, IsReadonly = byRef };
        var inspect = new Method("Inspect", f.Void, [new Parameter("lease", r.Type, new ParameterModifier(byRef, byRef, ownership))],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var body = HandBuiltModel.Block(Declare(r, f.New(1)), With(Ref(r), HandBuiltModel.Block(
            Declare(lease, Ref(r)), With(Ref(lease), HandBuiltModel.Block(Run(f.Call(inspect, Ref(lease))))))));

        var findings = Analyze(body);

        if(ownership == OwnershipKind.Borrowed)
        {
            Assert.Equal("MIST0230", Assert.Single(findings).Number.Value);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Fact]
    public void LeavingAnInnerScopeDoesNotClearAnOuterRestriction()
    {
        var outer = f.Local("outer");
        var inner = f.Local("inner");
        var a = f.Local("a");
        var body = HandBuiltModel.Block(Declare(outer, f.New(1)), Declare(inner, f.New(2)),
            With(Ref(outer), HandBuiltModel.Block(Alias(outer, a, With(Ref(inner), HandBuiltModel.Block()), Run(Drop(a))))));

        Assert.Equal("MIST0479", Assert.Single(Analyze(body)).Number.Value);
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void AContextBindingCannotDropTheAmbientValue(string shape, SubstructuralDiscipline discipline)
    {
        var r = new LocalVariable("context", Type(shape, discipline)) { IsContextBound = true, IsClauseBound = true };
        var body = HandBuiltModel.Block(Run(Drop(r)));
        var method = f.Function("Use", body);
        method.ContextBindingsList.Add(new ContextBinding(r.Type, r.Name));

        Assert.Contains(Analyze(body, method), diagnostic => diagnostic.Number.Value == "MIST0231");
    }

    [Theory]
    [InlineData("drop")]
    [InlineData("move")]
    [InlineData("return")]
    public void AContextBindingAndItsAliasesCannotConsumeTheAmbientValue(string action)
    {
        var r = new LocalVariable("context", f.Token) { IsContextBound = true, IsClauseBound = true };
        var a = f.Local("a");
        var b = f.Local("b");
        var body = HandBuiltModel.Block(Alias(r, a, Alias(a, b, Consume(b, action))));
        var method = new Method("Use", action == "return" ? f.Token : f.Void, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
            Body = body,
            ReturnOwnership = action == "return" ? OwnershipKind.Owned : OwnershipKind.Unrestricted,
        };
        method.ContextBindingsList.Add(new ContextBinding(r.Type, r.Name));

        Assert.Contains(Analyze(body, method), diagnostic => diagnostic.Number.Value == (action == "drop" ? "MIST0231" : "MIST0508"));
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void AContextBindingMayBeReadAndLent(string shape, SubstructuralDiscipline discipline)
    {
        var r = new LocalVariable("context", Type(shape, discipline)) { IsContextBound = true, IsClauseBound = true };
        var peek = new Method("Peek", f.Void, [Owned("v", r.Type, OwnershipKind.Frozen)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var body = HandBuiltModel.Block(Run(f.Count(r)), Run(f.Call(peek, Ref(r))));

        var method = f.Function("Use", body);
        method.ContextBindingsList.Add(new ContextBinding(r.Type, r.Name));

        Assert.Empty(Analyze(body, method));
    }

    [Theory]
    [InlineData(SubstructuralDiscipline.Relevant)]
    [InlineData(SubstructuralDiscipline.None)]
    public void RelevantAndUnrestrictedContextValuesRemainConsumable(SubstructuralDiscipline discipline)
    {
        var r = new LocalVariable("context", Type("class", discipline)) { IsContextBound = true };
        Assert.Empty(Analyze(HandBuiltModel.Block(Run(Drop(r)))));
    }
}