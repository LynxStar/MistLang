using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class AliasExpansionTests
{
    [Theory]
    [InlineData("plain")]
    [InlineData("constructed")]
    [InlineData("unresolved")]
    [InlineData("alias")]
    [InlineData("qualified")]
    public void ASubjectWithoutAResolvedAliasConstructionIsReturnedWithoutClosing(string shape)
    {
        var plain = HandBuiltModel.Class("Plain");
        IMistType subject = shape switch
        {
            "constructed" => new ConstructedType(plain, []),
            "unresolved" => new ConstructedType(Alias(null), []),
            "alias" => Alias(plain),
            "qualified" => new QualifiedType(plain, OwnershipKind.ReadonlyRef),
            _ => plain,
        };

        Assert.Same(subject, AliasExpansion.Expand(subject, new Closing()));
    }

    [Theory]
    [InlineData(-1, true, false)]
    [InlineData(0, false, false)]
    [InlineData(0, true, false)]
    [InlineData(0, true, true)]
    [InlineData(1, true, true)]
    public void OnlyAPackWithADomainAttemptsBindingAndAFailedBindingKeepsTheWrittenArguments(
        int absorbing, bool hasDomain, bool binds)
    {
        var target = HandBuiltModel.Class("Target");
        var domain = HandBuiltModel.Class("Domain");
        var alias = Alias(target);
        alias.TypeParametersList.Add(new TypeParameter("First", 0, alias.Scope, alias));
        alias.TypeParametersList.Add(new TypeParameter("Second", 1, alias.Scope, alias));
        if(absorbing >= 0 && hasDomain)
        {
            alias.TypeParametersList[absorbing].Domain = domain;
        }

        IMistType[] written = [HandBuiltModel.Class("Written")];
        IMistType[] bound = [HandBuiltModel.Class("Bound")];
        var subject = new ConstructedType(alias, written);
        var result = new ConstructedType(Alias(target), []);
        var calls = new List<string>();
        var attemptsBinding = absorbing >= 0 && hasDomain;
        var closing = new Closing
        {
            FindSlot = actual =>
            {
                Assert.Same(alias, actual);
                calls.Add("slot");
                return absorbing < 0 ? null : absorbing;
            },
            Bind = (actual, arguments, slot, actualDomain) =>
            {
                Assert.Same(alias, actual);
                Assert.Same(written, arguments);
                Assert.Equal(absorbing, slot);
                Assert.Same(domain, actualDomain);
                calls.Add("bind");
                return binds ? bound : null;
            },
            Apply = (actual, arguments, actualTarget) =>
            {
                Assert.Same(alias, actual);
                Assert.Same(attemptsBinding && binds ? bound : written, arguments);
                Assert.Same(target, actualTarget);
                calls.Add("substitute");
                return result;
            },
        };

        Assert.Same(result, AliasExpansion.Expand(subject, closing));
        Assert.Equal(attemptsBinding ? ["slot", "bind", "substitute"] : new[] { "slot", "substitute" }, calls);
    }

    [Theory]
    [InlineData(OwnershipKind.ReadonlyRef, true)]
    [InlineData(OwnershipKind.Borrowed, true)]
    [InlineData(OwnershipKind.Owned, true)]
    [InlineData(OwnershipKind.ReadonlyRef, false)]
    public void OnlyAChangedReferentIsQualifiedAfterSubstitutionWithItsWrittenOwnership(OwnershipKind ownership, bool changed)
    {
        var target = HandBuiltModel.Class("Target");
        var alias = Alias(target);
        var subject = new QualifiedType(new ConstructedType(alias, []), ownership);
        var referent = HandBuiltModel.Class("Expanded");
        var result = HandBuiltModel.Class("Qualified");
        var calls = new List<string>();
        var closing = new Closing
        {
            FindSlot = _ => null,
            Apply = (_, _, _) =>
            {
                calls.Add("substitute");
                return changed ? referent : subject.ReferentType;
            },
            QualifyReferent = (actual, actualOwnership) =>
            {
                Assert.Same(referent, actual);
                Assert.Equal(ownership, actualOwnership);
                calls.Add("qualify");
                return result;
            },
        };

        Assert.Same(changed ? result : subject, AliasExpansion.Expand(subject, closing));
        Assert.Equal(changed ? ["substitute", "qualify"] : new[] { "substitute" }, calls);
    }

    private static TypeAlias Alias(IMistType? target)
    {
        return new TypeAlias("Alias", "Tests", null, null, new TypeAliasDeclarationNode()) { AliasedType = target };
    }

    private sealed class Closing : IAliasExpansionClosing
    {
        public Func<ITypeAlias, int?> FindSlot { get; init; } = _ => throw new InvalidOperationException();
        public Func<ITypeAlias, IReadOnlyList<IMistType>, int, IMistType, IReadOnlyList<IMistType>?> Bind { get; init; }
            = (_, _, _, _) => throw new InvalidOperationException();
        public Func<ITypeAlias, IReadOnlyList<IMistType>, IMistType, IMistType> Apply { get; init; }
            = (_, _, _) => throw new InvalidOperationException();
        public Func<IMistType, OwnershipKind, IMistType> QualifyReferent { get; init; }
            = (_, _) => throw new InvalidOperationException();

        public IMistType Qualify(IMistType referent, OwnershipKind ownership)
        {
            return QualifyReferent(referent, ownership);
        }

        public int? AbsorbingSlot(ITypeAlias alias)
        {
            return FindSlot(alias);
        }

        public IReadOnlyList<IMistType>? BindPack(ITypeAlias alias, IReadOnlyList<IMistType> arguments, int absorbing, IMistType domain)
        {
            return Bind(alias, arguments, absorbing, domain);
        }

        public IMistType Substitute(ITypeAlias alias, IReadOnlyList<IMistType> bound, IMistType target)
        {
            return Apply(alias, bound, target);
        }
    }
}