using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;
using SourceSpan = Storm.Runtime.SourceSpan;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class StatedMethodArgumentFailureTests
{
    [Fact]
    public void FailedQualificationKeepsItsErrorAndOnlyItsOriginalDiagnostic()
    {
        var f = new BindingFragments();
        _ = f.Built.Model.GetOrAddNamespace("Probe");
        var receiver = new NamespaceReferenceExpression(HandBuiltModel.Node(), "Probe");
        var source = new SourceText("stated-arguments.mist", "Probe.Missing<MissingType>;");
        var suffix = Suffix(source, "Missing", 5, 21);
        var member = Assert.IsType<ErrorExpression>(
            PostfixBinder.BindMemberAccess(suffix, receiver, "Missing", f.Binding, f.Builder));
        var original = Assert.Single(f.Diagnostics.Admitted);
        Assert.Same(ProgramModelDiagnostics.UnresolvedIdentifier, original.Descriptor);

        var result = StatedMethodArguments.Bind(member, suffix.TypeArgs, "Missing", suffix, f.Binding, f.Builder);

        Assert.Same(member, result);
        Assert.Same(original, Assert.Single(f.Diagnostics.Admitted));
    }

    [Fact]
    public void ResolvedFieldRefusesStatedArgumentsAtTheAccessWithoutResolvingThem()
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Api");
        var field = new Field("Count", f.Built.Type("Int32"), OwnershipKind.Unrestricted, DeclarationFragments.Public)
        {
            DeclaringType = owner,
        };
        owner.FieldsList.Add(field);
        var receiver = f.Local("api", owner);
        var source = new SourceText("stated-arguments.mist", "api.Count<MissingType>;");
        var suffix = Suffix(source, "Count", 3, 19);
        var member = Assert.IsType<MemberAccessExpression>(
            PostfixBinder.BindMemberAccess(suffix, receiver, "Count", f.Binding, f.Builder));
        Assert.Same(field, Assert.IsType<FieldResult>(member.Member).Field);
        Assert.False(member.IsFailed);
        Assert.Empty(f.Diagnostics.Admitted);

        var result = Assert.IsType<ErrorExpression>(
            StatedMethodArguments.Bind(member, suffix.TypeArgs, "Count", suffix, f.Binding, f.Builder));

        Assert.Same(suffix, result.Node);
        Assert.Null(result.DeferredDiagnostic);
        var diagnostic = Assert.Single(f.Diagnostics.Admitted);
        Assert.Same(ProgramModelDiagnostics.TypeArgumentsOnANonMethod, diagnostic.Descriptor);
        Assert.Equal("MIST0388", diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(new NameValue("Count"), Assert.Single(diagnostic.Arguments));
        Assert.Equal(new SourceRange(new SourceIdentity(source), 3, 19), diagnostic.Location);
    }

    private static GenericMethodGroupSuffixPostfixSuffixNode Suffix(SourceText source, string name, int offset, int length)
    {
        return new GenericMethodGroupSuffixPostfixSuffixNode
        {
            Origin = new ParsedOrigin(source),
            Span = new SourceSpan(offset, length),
            Name = MistTypeGenerator.MakeToken(name, offset + 1),
            TypeArgs = BindingFragments.TypeArguments("MissingType"),
        };
    }
}