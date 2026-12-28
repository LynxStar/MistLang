// Tier 2 (Functional): purity Requirement 12.2, judged by the declaration-shape rule on a hand-built alias
// whose predicate reads the getter, since a predicate is judged where it is declared.

using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class StablePureGetterTests
{
    private readonly PuritySpecFragments fixture = new();

    private const string OverMutable = "MIST0175";

    [Fact]
    public void GetterCallingADeclaredPureMethod()
    {
        Assert.Empty(fixture.Refined(stable: true, (jar, a) => fixture.Sum(jar, PuritySpecFragments.Pure, fixture.Arithmetic(PuritySpecFragments.Own(a), BinaryOperatorKind.Add, PuritySpecFragments.Own(fixture.B(jar))))));
    }

    [Fact]
    public void GetterCallingAnInferredPureMethod()
    {
        Assert.Empty(fixture.Refined(stable: true, (jar, a) => fixture.Sum(jar, PuritySpecFragments.Public, fixture.Arithmetic(PuritySpecFragments.Own(a), BinaryOperatorKind.Add, PuritySpecFragments.Own(fixture.B(jar))))));
    }

    [Fact]
    public void GetterCallingAMethodThatCallsAnotherPureMethod()
    {
        Assert.Empty(fixture.Refined(stable: true, (jar, a) => fixture.Sum(jar, PuritySpecFragments.Public, fixture.Arithmetic(PuritySpecFragments.Call(fixture.Twice(jar), null, 0, PuritySpecFragments.Own(a)), BinaryOperatorKind.Add, PuritySpecFragments.Own(fixture.B(jar))))));
    }

    [Fact]
    public void GetterCallingAStaticPureMethod()
    {
        Assert.Empty(fixture.Refined(stable: true, (jar, _) => fixture.Sum(jar, PuritySpecFragments.PureStatic, fixture.Number(3))));
    }

    [Fact]
    public void GetterReadingAMutableField()
    {
        var finding = Assert.Single(fixture.Refined(stable: false, (_, a) => PuritySpecFragments.Own(a)));

        Assert.Equal(OverMutable, finding.Number.Value);
        Assert.Contains("Both", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void GetterCallingAMethodReadingAMutableField()
    {
        var finding = Assert.Single(fixture.Refined(stable: false, (jar, a) => PuritySpecFragments.Call(PuritySpecFragments.Method(jar, "Cur", fixture.Integer, PuritySpecFragments.Public, PuritySpecFragments.Returning(PuritySpecFragments.Own(a))))));

        Assert.Equal(OverMutable, finding.Number.Value);
        Assert.Contains("Both", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void GetterCallingALocalReadonlyMethodReadingAMutableField()
    {
        var finding = Assert.Single(fixture.Refined(stable: false, (jar, a) => PuritySpecFragments.Call(PuritySpecFragments.Method(jar, "Cur", fixture.Integer, PuritySpecFragments.LocalReadonly, PuritySpecFragments.Returning(PuritySpecFragments.Own(a))))));

        Assert.Equal(OverMutable, finding.Number.Value);
        Assert.Contains("Both", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void GetterAddingAMutableStatic()
    {
        var finding = Assert.Single(fixture.Refined(stable: true, (_, a) => fixture.Arithmetic(PuritySpecFragments.Own(a), BinaryOperatorKind.Add, PuritySpecFragments.StaticRead(fixture.Counter))));

        Assert.Equal(OverMutable, finding.Number.Value);
        Assert.Contains("Both", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void GetterCallingAMethodReadingAMutableStatic()
    {
        var finding = Assert.Single(fixture.Refined(stable: true, (jar, a) => fixture.Arithmetic(PuritySpecFragments.Own(a), BinaryOperatorKind.Add, PuritySpecFragments.Call(PuritySpecFragments.Method(jar, "Now", fixture.Integer, PuritySpecFragments.Public, PuritySpecFragments.Returning(PuritySpecFragments.StaticRead(fixture.Counter)))))));

        Assert.Equal(OverMutable, finding.Number.Value);
        Assert.Contains("Both", finding.Message, StringComparison.Ordinal);
    }
}