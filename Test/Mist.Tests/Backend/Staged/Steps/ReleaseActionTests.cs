using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Requests;
using Mist.Backends.CSharpTranspiler.Staged.Steps;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.ProgramModel.Model;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend.Staged.Steps;

[Trait("Tier", "1")]
public sealed class ReleaseActionTests
{
    private readonly LifetimeFragments f = new();

    private LoweredBody Lower(Method method, LifetimePlan plan)
    {
        return BodyLowering.Lower(new BodyRequest(method, method.Body!, TypeSubstitution.Empty, plan, new([]), f.Boolean, f.Int32, new(), Unit: f.Void));
    }

    private ClassType Linear(string name, Func<ClassType, IMistType> yields)
    {
        var type = Class(name);
        type.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        type.MethodsList.Add(new Method("Drop", yields(type), [], default) { DeclaringType = type });
        type.ConstructorsList.Add(new Constructor(name, type, [new Parameter("id", f.Int32)], default) { DeclaringType = type });
        return type;
    }

    private Release Ending(ClassType type)
    {
        var declaration = LifetimeFragments.Declare(f.Local("held", type), f.New(1, type));
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement> { [declaration.Local] = declaration });
        plan.Owe(declaration.Local);
        var steps = Lower(f.Function("Hold", Block(declaration)), plan).Block.Statements;
        var held = Assert.IsType<OnExit>(steps[1]);
        return Assert.IsType<Release>(Assert.Single(held.Cleanup.Statements));
    }

    [Fact]
    public void AReleaseCarriesTheCallThatEndsItsPlace()
    {
        var release = Ending(f.Token);

        var call = Assert.IsType<Call>(Assert.IsType<Evaluate>(Assert.Single(release.Action.Statements)).Operation);
        Assert.Equal("Drop", call.Target.Declaration.Name);
        Assert.Same(release.Target, call.Receiver);
    }

    [Fact]
    public void AYieldedValueThatOwesAReleaseIsEndedInTurnAndTheChainStopsWhereNothingIsOwed()
    {
        var box = Linear("Box", _ => f.Token);

        var release = Ending(box);

        Assert.True(release.Action.Statements is [Declare { Initial: Call { Target.Declaration.Name: "Drop" } } yielded, Release { Target: LocalPlace next } inner]
            && next.Local == yielded.Local && ReferenceEquals(yielded.Local.Type, f.Token)
            && inner.Action.Statements is [Evaluate { Operation: Call { Receiver: LocalPlace last } }] && last.Local == yielded.Local);
    }

    [Fact]
    public void AChainThatComesBackToItsOwnTypeIsOneMemberThatCallsItselfUntilNothingIsYielded()
    {
        var count = Linear("Count", self => f.Model.Interner.GetOrCreateUnionType([self, f.Void]));

        var release = Ending(count);

        var routine = Assert.IsType<Call>(Assert.IsType<Evaluate>(Assert.Single(release.Action.Statements)).Operation).Target;
        Assert.True(routine.Declaration is MemberBody { Origin: var origin } && ReferenceEquals(origin, count));
        var steps = Lower(routine.Declaration, new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>())).Block.Statements;
        var yielded = Assert.IsType<Declare>(steps[0]);
        var whole = Assert.IsType<Release>(steps[1]);
        Assert.True(steps.Count == 2 && yielded.Initial is Call { Target.Declaration.Name: "Drop", Receiver: LocalValue { Local.Kind: LoweredLocalKind.Self } }
            && whole.Target is LocalPlace held && held.Local == yielded.Local);
        Assert.True(whole.Action.Statements is [Declare { Initial: Test { Kind: TestKind.IsPresent, Value: LocalPlace tested } }, Branch { Otherwise: null } present]
            && tested.Local == yielded.Local
            && present.Then.Statements is [Declare { Initial: Mist.Backends.CSharpTranspiler.Staged.Data.Convert { Kind: ConvertKind.Unwrap } } opened, Release { Target: LocalPlace next } again]
            && next.Local == opened.Local && ReferenceEquals(opened.Local.Type, count)
            && again.Action.Statements is [Evaluate { Operation: Call repeated }] && repeated.Target == routine);
    }
}