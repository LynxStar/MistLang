using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// A newtype's clone reads a dependent slot as the literal closing it, where its source reads the slot's
/// parameter; a member reached on either read is the domain's instance member, so the clone binds every
/// member call on a slot's value that its source does (MIST-2639).
/// </summary>
[Trait("Tier", "2")]
public sealed class SlotValueMemberBindingTests
{
    private readonly BindingFragments f = new();

    public static TheoryData<string, object> Closings => new()
    {
        { "Int32", 5L },
        { "Int64", -3L },
        { "Char", 'x' },
        { "Boolean", true },
    };

    [Theory]
    [MemberData(nameof(Closings))]
    public void AMethodOnALiteralClosingsRead_IsTheDomainsInstanceMethodAsOnTheSlotsParameter(string domainName, object value)
    {
        var domain = f.Built.Type(domainName);
        var toString = BindingFragments.Member(domain, "ToString", f.Built.Type("String"));

        var onClosing = Access(Lifted(domain, value), "ToString");
        var onParameter = Access(Parameter(domain), "ToString");

        Assert.Same(toString, Assert.Single(Assert.IsType<MethodGroupExpression>(onClosing).Candidates));
        Assert.Same(toString, Assert.Single(Assert.IsType<MethodGroupExpression>(onParameter).Candidates));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AStaticMemberOfTheDomain_IsUnreachableFromALiteralClosingsReadAsFromTheSlotsParameter()
    {
        var domain = f.Built.Type("Int32");
        domain.MethodsList.Add(new Method("Parse", domain, [], DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = domain,
            Scope = domain.Scope,
        });

        _ = Access(Lifted(domain, 5L), "Parse");
        _ = Access(Parameter(domain), "Parse");

        Assert.Equal(2, f.Diagnostics.ToImmutableArray().Count(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void TheDomainNamedAsAType_StillReachesOnlyItsStatics()
    {
        var domain = f.Built.Type("Int32");
        _ = BindingFragments.Member(domain, "ToString", f.Built.Type("String"));

        _ = Access(new TypeReferenceExpression(HandBuiltModel.Node(), domain), "ToString");

        _ = Assert.Single(f.Diagnostics.ToImmutableArray(), diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    private Expression Access(Expression receiver, string member)
    {
        return PostfixBinder.BindMemberAccess(HandBuiltModel.Node(), receiver, member, f.Binding, f.Builder);
    }

    private TypeReferenceExpression Lifted(IMistType domain, object value)
    {
        var lifted = value switch
        {
            bool flag => f.Built.Interner.LiftLiteral(domain, flag),
            char character => f.Built.Interner.LiftLiteral(domain, character),
            _ => f.Built.Interner.LiftLiteral(domain, (long)value),
        };

        return new TypeReferenceExpression(HandBuiltModel.Node(), lifted);
    }

    private static TypeReferenceExpression Parameter(ClassType domain)
    {
        var owner = HandBuiltModel.Class("Counter<>");
        var slot = new TypeParameter("N", 0, owner.Scope, owner) { IsDependent = true, Domain = domain };
        owner.TypeParametersList.Add(slot);

        return new TypeReferenceExpression(HandBuiltModel.Node(), slot);
    }
}