using System.Reflection;
using Mist.Generated;

namespace Mist.StormIntegration.Tests;

[Trait("Tier", "4")]
public sealed class StormTargetTests(StormReference reference) : IClassFixture<StormReference>
{
    private static readonly Assembly Selected = typeof(CompilationUnitNode).Assembly;

    [Fact]
    public void TheCompilerHoldsNoSyntaxOutsideTheSelectedTarget()
    {
        var target = typeof(StormTargetTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(attribute => attribute.Key == "StormTarget").Value;
        var compiler = typeof(Driver.CompilerDriver).Assembly;

        Assert.Equal(target, Selected.GetName().Name);
        Assert.Equal(Selected, typeof(Storm.Runtime.SyntaxNode).Assembly);
        Assert.Equal(Selected == compiler, StormSurface.TypesOf(compiler).Any(type => typeof(Storm.Runtime.SyntaxNode).IsAssignableFrom(type)));
        Assert.Equal(Selected == compiler, compiler.GetTypes().Any(type => type.Namespace == "Storm.Runtime"));
    }

    [Fact]
    public void EveryMemberOfTheReferenceKeepsItsNameTypeAndValue()
    {
        var expected = StormSurface.TypesOf(reference.Assembly).SelectMany(StormSurface.Members).ToList();
        var actual = StormSurface.TypesOf(Selected).SelectMany(StormSurface.Members).ToList();

        Assert.NotEmpty(expected);
        Assert.Equal([], expected.Except(actual));
    }

    [Theory]
    [InlineData("namespace A.type.B;\r\n\r\n// lead\r\nusing System;\r\nclass C<T> : Base, IOther where T : class { int x = 1; } // tail\r\n")]
    [InlineData("class C { void M() { var s = $\"a{1 + b}c\"; x = y = 2; if (a == b && c) { return; } F<A<int>>(1, ref z); } }")]
    [InlineData("abstract I { type Slot : IOne where T : struct; } enum E : byte { A, B = 2 } type N = new int;")]
    [InlineData("class C { void M() { int ; } }")]
    [InlineData("class C { # }\nclass D {")]
    [InlineData("")]
    public void TheSameSourceReadsTheSame(string source)
    {
        Assert.Equal(StormSurface.Read(reference.Assembly, source), StormSurface.Read(Selected, source));
    }
}