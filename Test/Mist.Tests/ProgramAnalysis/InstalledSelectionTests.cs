using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class InstalledSelectionTests
{
    private readonly LifetimeFragments f = new();

    public static TheoryData<string, string> Consumptions
    {
        get
        {
            var cases = new TheoryData<string, string>();
            foreach(var selection in new[] { "switch", "coalesce" })
            {
                foreach(var action in new[] { "argument", "binding", "drop", "return" })
                {
                    cases.Add(selection, action);
                }
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(Consumptions))]
    public void ASelectionCannotHideInstalledConsumption(string selection, string action)
    {
        var r = f.Local("r");
        var value = f.Selected(selection, Ref(r), Ref(r));
        var consume = new Method("Consume", f.Void, [Owned("value", f.Token)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        Statement consuming = action switch
        {
            "argument" => Run(f.Call(consume, value)),
            "binding" => Declare(f.Local("alias", ownership: OwnershipKind.Owned), value),
            "drop" => Run(DropOf(value)),
            _ => Return(value),
        };
        var body = HandBuiltModel.Block(Declare(r, f.New(1)), With(Ref(r), HandBuiltModel.Block(consuming)));

        Assert.Equal(action == "drop" ? "MIST0231" : "MIST0479", Assert.Single(f.AnalyzeMoves(body, f.Token)).Number.Value);
    }

    [Theory]
    [InlineData("switch")]
    [InlineData("coalesce")]
    public void ASelectedInstallationProtectsTheOriginalNameAndReleasesItAtPop(string selection)
    {
        var r = f.Local("r");
        var body = HandBuiltModel.Block(Declare(r, f.New(1)),
            With(f.Selected(selection, Ref(r), Ref(r)), HandBuiltModel.Block(Run(Drop(r)))), Run(Drop(r)));

        var diagnostics = f.AnalyzeMoves(body, f.Token);

        Assert.Equal(["MIST0231", "MIST0227"], diagnostics.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("switch")]
    [InlineData("coalesce")]
    public void AFreshArmLaunderingAnInstalledValueStillRefusesTheAlias(string selection)
    {
        var r = f.Local("r");
        var alias = f.Local("alias", ownership: OwnershipKind.Owned);
        var body = HandBuiltModel.Block(Declare(r, f.New(1)), With(Ref(r), HandBuiltModel.Block(
            Declare(alias, f.Selected(selection, Ref(r), f.New(2))))));

        Assert.Equal("MIST0479", Assert.Single(f.AnalyzeMoves(body, f.Token)).Number.Value);
    }

    [Theory]
    [InlineData("switch")]
    [InlineData("coalesce")]
    public void ASelectionOfFreshUnrelatedInstancesStaysIndependent(string selection)
    {
        var alias = f.Local("alias");
        var body = HandBuiltModel.Block(Declare(alias, f.Selected(selection, f.New(1), f.New(2))), Run(Drop(alias)));

        Assert.Empty(f.AnalyzeMoves(body, f.Token));
    }

    [Theory]
    [InlineData("switch")]
    [InlineData("coalesce")]
    public void SelectingAScalarReadOfTheInstalledValueIsAdmitted(string selection)
    {
        var type = f.DisciplinedValue("class", SubstructuralDiscipline.Linear);
        var r = f.Local("r", type);
        var body = HandBuiltModel.Block(Declare(r, Fresh(type)), With(Ref(r), HandBuiltModel.Block(
            Declare(f.Local("n", f.Int32), f.Selected(selection, f.Count(r), f.Count(r))))));

        Assert.Empty(f.AnalyzeMoves(body, type));
    }

    [Theory]
    [InlineData("switch")]
    [InlineData("coalesce")]
    public void ASelectedExplicitLoanPermitsNonOwningNestedInstallationAndLending(string selection)
    {
        var r = f.Local("r");
        var lease = f.Local("lease", ownership: OwnershipKind.Frozen);
        var inspect = new Method("Inspect", f.Void, [Owned("value", f.Token, OwnershipKind.Frozen)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var nested = With(f.Selected(selection, Ref(lease), Ref(lease)),
            HandBuiltModel.Block(Run(f.Call(inspect, f.Selected(selection, Ref(lease), Ref(lease))))));
        var outer = With(Ref(r), HandBuiltModel.Block(Declare(lease, f.Selected(selection, Ref(r), Ref(r))), nested));
        var body = HandBuiltModel.Block(Declare(r, f.New(1)), outer);

        var results = OwnershipResults.Of(f.Model.Context(new OwnershipCheckAnalyzer(), new DiagnosticBag(), body, [f.Token, f.Sink]));

        Assert.Equal(true, results.Takes(outer));
        Assert.Equal(false, results.Takes(nested));
        Assert.Empty(f.AnalyzeMoves(body, f.Token));
    }
}