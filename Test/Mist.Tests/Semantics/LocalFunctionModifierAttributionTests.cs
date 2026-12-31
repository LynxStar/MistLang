using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class LocalFunctionModifierAttributionTests
{
    [Fact]
    public void IntrinsicIsReportedAtTheDeclaration()
    {
        AssertForbidden("intrinsic");
    }

    [Fact]
    public void BareReadonlyIsReportedAtTheDeclaration()
    {
        AssertForbidden("readonly");
    }

    [Fact]
    public void OwnedIsReportedAtTheDeclaration()
    {
        AssertForbidden("owned");
    }

    [Fact]
    public void RefIsReportedAtTheDeclaration()
    {
        AssertForbidden("ref");
    }

    [Fact]
    public void AffineIsReportedAtTheDeclaration()
    {
        AssertForbidden("affine");
    }

    [Fact]
    public void PureIsAdmittedWithImpliedReadonly()
    {
        AssertAdmittedReadonly("pure");
    }

    [Fact]
    public void LocalReadonlyIsAdmitted()
    {
        AssertAdmittedReadonly("local readonly");
    }

    private static void AssertForbidden(string keyword)
    {
        var declarationText = $"{keyword} Void Probe() {{ }}";
        var source = new SourceText("local-function.mist", $"    {declarationText}\n");
        var statement = (LocalFunctionDeclarationStatementStatementNode)ParsedSyntax.Parse(
            source.Contents, MistParser.WithPositions.ParseStatement, source.Path);

        var fragments = Declare(statement);

        var diagnostic = Assert.Single(fragments.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0369", diagnostic.Number.Value);
        Assert.Equal(new EnumValue(keyword), Assert.Single(diagnostic.Arguments));
        Assert.Equal(new SourceRange(new SourceIdentity(source), 4, declarationText.Length), diagnostic.Location);
    }

    private static void AssertAdmittedReadonly(string modifiers)
    {
        var statement = (LocalFunctionDeclarationStatementStatementNode)ParsedSyntax.Statement($"{modifiers} Void Probe() {{ }}");

        var fragments = Declare(statement);

        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
        Assert.True(fragments.Scope.LocalFunctions[statement.LocalFunction].Modifiers.IsReadonly);
    }

    private static BindingFragments Declare(LocalFunctionDeclarationStatementStatementNode statement)
    {
        var fragments = new BindingFragments();
        LocalFunctionBinder.Declare([statement],
            fragments.Binding, fragments.Builder);
        return fragments;
    }
}