using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class NamedTypeLookupTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("open", true)]
    [InlineData("failed", false)]
    [InlineData("error", false)]
    [InlineData("pack", false)]
    public void OnlyAnOpenScalarSlotNeedsAnAttributeDiagnostic(string form, bool expected)
    {
        var scope = new AttributeScope(new Scope(null));
        var parameter = new TypeParameter("N", 0, scope, null)
        {
            IsDependent = true,
            PackKind = form == "pack" ? TypePackKind.Bracketed : TypePackKind.None,
        };
        var result = new TypeResult(form == "error" ? ErrorType.Instance : parameter, null, form == "failed", parameter);

        Assert.Equal(expected, ScopeResolver.NonconstantAttributeSlot(result, scope));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, null, "fail")]
    [InlineData(false, null, "begin 2|read|bind A|display A|snapshot A|bind B|snapshot B|Part<A>")]
    [InlineData(false, "< T >", "begin 2|read|bind A|snapshot A|bind B|snapshot B|Part< T >")]
    public void InheritedArgumentsBindOncePerCandidateOutsideNestedProbes(bool probing, string? written, string expected)
    {
        var site = new AmbiguitySite(probing, written);
        var result = new AmbiguousResult([new TypeResult(HandBuiltModel.Class("A")), new TypeResult(HandBuiltModel.Class("B"))], 1);

        NamedTypeLookup.Ambiguity(result, "Part<>", "Part", BindingFragments.TypeArguments("T"), site);

        Assert.Equal(expected, string.Join("|", site.Events));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AFailedTypeStillRecordsTheOriginalNamingWithoutAnotherDiagnostic()
    {
        var f = new BindingFragments();
        var declared = HandBuiltModel.Class("AliasTarget");
        var scope = new AnswerScope(new TypeResult(declared, null, true, null));
        var node = HandBuiltModel.Node();

        var result = f.Builder.Resolver.ResolveNamedTypeWithFailure("Alias", scope, node);

        Assert.True(result.IsFailed);
        Assert.Same(declared, result.Type);
        var naming = Assert.Single(f.Built.Model.TypeNamings.Namings);
        Assert.Same(declared, naming.NamedType);
        Assert.Same(node, naming.Node);
        Assert.Empty(f.Diagnostics.Admitted);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(0, 2, false)]
    [InlineData(1, 1, false)]
    [InlineData(1, 3, true)]
    public void InheritedAmbiguityCountsOnlyTypesAndKeepsTheirOrder(int depth, int count, bool inherited)
    {
        var f = new BindingFragments();
        var candidates = new List<LookupResult> { new NamespaceResult("Other") };
        var types = new[] { "Third", "First", "Second" }.Take(count).Select(name => HandBuiltModel.Class(name)).ToArray();
        candidates.AddRange(types.Select(type => new TypeResult(type)));
        var scope = new AnswerScope(new AmbiguousResult(candidates, depth));

        var result = f.Builder.Resolver.ResolveNamedTypeWithFailure("Part", scope, HandBuiltModel.Node());

        Assert.True(result.IsFailed);
        Assert.Same(ErrorType.Instance, result.Type);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Same(inherited ? ProgramModelDiagnostics.AmbiguousInheritedType : ProgramModelDiagnostics.AmbiguousIdentifier, diagnostic.Descriptor);
        var sequence = Assert.IsType<SequenceValue>(diagnostic.Arguments[1]);
        if(inherited)
        {
            Assert.Equal(", ", sequence.Separator);
            Assert.Equal(types.Select(type => type.FullyQualifiedName), sequence.Items.Cast<TypeValue>().Select(item => item.Spelling));
        }
        else
        {
            Assert.Equal(candidates.Count, sequence.Items.Length);
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AConstrainedReceiverReportsTheMissingSlotByBothNames()
    {
        var f = new BindingFragments();
        var receiver = new TypeParameter("T", 0, f.Types, null);
        receiver.ConstraintsList.Add(new TypeConstraint(HandBuiltModel.Class("Bound")));
        f.Register(receiver);

        var result = f.Builder.Resolver.ResolveWithFailure(ParsedSyntax.TypeReference("T.Missing"), f.Types);

        Assert.True(result.IsFailed);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Same(ProgramModelDiagnostics.UnresolvedAssociatedType, diagnostic.Descriptor);
        Assert.Equal(["T", "Missing"], diagnostic.Arguments.Cast<NameValue>().Select(item => item.Name));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void AProjectionChecksTheSubstitutedTypeOnlyWithinAnAttribute(bool attribute, bool open, bool refused)
    {
        var f = new BindingFragments();
        var slot = new TypeParameter("Slot", 0, f.Types, null);
        var actual = new TypeParameter("N", 0, f.Types, null) { IsDependent = open };
        var property = new Property("Value", slot, DeclarationFragments.Public) { ProjectedParameter = slot };
        var found = new PropertyResult(property, HandBuiltModel.Class("Owner"), []);
        var substitution = TypeSubstitution.ForParameters([slot], [actual]);
        var scope = new Scope(attribute ? new AttributeScope(f.Types) : f.Types);

        Assert.Equal(refused, f.Builder.Resolver.RefuseOpenAttributeProjection(found, substitution, scope, HandBuiltModel.Node()));

        if(refused)
        {
            var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
            Assert.Same(ProgramModelDiagnostics.DependentValueInAttribute, diagnostic.Descriptor);
            Assert.Equal("N", Assert.IsType<NameValue>(Assert.Single(diagnostic.Arguments)).Name);
        }
        else
        {
            Assert.Empty(f.Diagnostics.Admitted);
        }
    }

    private sealed class AmbiguitySite(bool probing, string? text) : ITypeAmbiguitySite
    {
        public List<string> Events { get; } = [];

        public bool Probing => probing;

        public void Fail()
        {
            Events.Add("fail");
        }

        public void Ambiguous(string name, AmbiguousResult result)
        {
            throw new InvalidOperationException();
        }

        public void Begin(int count)
        {
            Events.Add($"begin {count}");
        }

        public string? Written(TypeArgumentListNode syntax)
        {
            Events.Add("read");
            return text;
        }

        public IReadOnlyList<IMistType> Bind(IMistType candidate, TypeArgumentListNode syntax)
        {
            Events.Add($"bind {candidate.Name}");
            return [candidate];
        }

        public string Display(IReadOnlyList<IMistType> arguments)
        {
            Events.Add($"display {arguments[0].Name}");
            return arguments[0].Name;
        }

        public void Snapshot(TypeResult candidate, IReadOnlyList<IMistType>? arguments, string? written)
        {
            Assert.Equal(text, written);
            Assert.Same(candidate.Type, Assert.Single(arguments!));
            Events.Add($"snapshot {candidate.Type.Name}");
        }

        public void Inherited(string name, string separator)
        {
            Events.Add(name);
        }
    }

    private sealed class AnswerScope(LookupResult answer) : Scope(null)
    {
        internal override LookupResult Lookup(LookupRequest request)
        {
            Assert.Equal(MemberVisibility.None, request.Visibility);
            return answer;
        }
    }
}