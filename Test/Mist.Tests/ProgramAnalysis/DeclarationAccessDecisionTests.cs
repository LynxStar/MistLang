using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationFragments;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

public sealed class DeclarationAccessDecisionTests
{
    private readonly DeclarationFragments fragment = new();
    private readonly MistAssembly library = new("Library", MistAssemblyKind.Reference);
    private ClassType Int => fragment.Built.Type("Int32");

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("open", Accessibility.Public)]
    [InlineData("shared", Accessibility.Internal)]
    [InlineData("ReadGuarded", Accessibility.Protected)]
    [InlineData("ReadOwn", Accessibility.Private)]
    public void AnAccessInsideTheMembersDomain_IsAdmitted(string member, Accessibility access)
    {
        var owner = fragment.Class("Owner");
        var caller = fragment.Class("Outsider");
        if(member == "ReadGuarded")
        {
            var derived = fragment.Class("Derived");
            derived.BaseType = owner;
            Assert.Null(AccessDomains.Refusal(derived, derived.Assembly, access, owner, derived));
            Assert.Null(AccessDomains.Refusal(derived, derived.Assembly, access, owner, null));
            Assert.Null(AccessDomains.Refusal(fragment.Class("Inner", derived), derived.Assembly, access, owner, derived));
            Assert.Null(AccessDomains.Refusal(caller, caller.Assembly, Accessibility.Public, derived, derived));
        }
        else if(member == "ReadOwn")
        {
            var nested = fragment.Class("Nested", owner);
            Assert.Null(AccessDomains.Refusal(owner, owner.Assembly, access, owner, owner));
            Assert.Null(AccessDomains.Refusal(owner, owner.Assembly, access, owner, null));
            Assert.Null(AccessDomains.Refusal(nested, nested.Assembly, access, owner, owner));
            Assert.Null(AccessDomains.Refusal(nested, nested.Assembly, Accessibility.Protected, owner, owner));
            Assert.Null(AccessDomains.Refusal(caller, caller.Assembly, Accessibility.Public, owner, owner));
        }
        else
        {
            Assert.Null(AccessDomains.Refusal(caller, caller.Assembly, access, owner, owner));
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AliasOfSealedClassIsAdmitted()
    {
        var final = fragment.Class("Final");
        final.Modifiers = Public with { IsSealed = true };
        var alias = fragment.Alias("Renamed", final, access: Accessibility.Internal);
        fragment.Namings.Add(new TypeNaming(alias, Node(30), fragment.Class("Probe"), alias.Assembly));

        Assert.Empty(fragment.Run(new AccessibilityAnalyzer()));
        Assert.Empty(fragment.Run(new DeclarationShapeAnalyzer()));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("readonly")]
    [InlineData("nested-result")]
    public void PublicMethodIsAdmitted(string shape)
    {
        var owner = fragment.Class(shape == "readonly" ? "ReadonlyMethod" : "Outer");
        IMistType result = Int;
        if(shape == "nested-result")
        {
            var inner = new Newtype("Inner", "Refusal", owner.Scope, owner, ParsedSyntax.Parse("type Inner = new int;", MistParser.WithPositions.ParseNewtypeDeclaration)) { Modifiers = Public, SourceType = Int };
            owner.NestedTypes.Add(inner);
            fragment.Types.Add(inner);
            result = inner;
        }

        var method = new Method(shape == "readonly" ? "Get" : "Make", result, [], Public with { IsReadonly = shape == "readonly" })
        {
            DeclaringType = owner,
            DeclarationNode = Node(20),
        };
        owner.MethodsList.Add(method);
        fragment.Owner = fragment.Class("Probe");
        fragment.Root = new InvocationExpression(Node(30), HandBuiltRefinements.Local(owner), [], result, method, []);

        Assert.Empty(fragment.Run(new AccessibilityAnalyzer()));
        Assert.Empty(fragment.Run(new DeclarationShapeAnalyzer()));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void DistinctEnumMembersAreAdmitted()
    {
        Int.Modifiers = Public with { IsReadonly = true, IsIntrinsic = true };
        var distinct = new EnumType("Distinct", "Refusal", new Scope(null), null, ParsedSyntax.Parse("enum Distinct : int { A = 1, B = 2 }", MistParser.WithPositions.ParseEnumDeclaration)) { UnderlyingType = Int, Modifiers = Public };
        distinct.MembersList.AddRange([new EnumMember("A", false, Literal(Int, 1L)), new EnumMember("B", false, Literal(Int, 2L))]);
        fragment.Types.Add(distinct);
        fragment.Namings.Add(new TypeNaming(distinct, Node(30), fragment.Class("Probe"), distinct.Assembly));

        Assert.Empty(fragment.Run(new AccessibilityAnalyzer()));
        Assert.Empty(fragment.Run(new DeclarationShapeAnalyzer()));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void StringAndReadonlyClassMayUnderlieEnums()
    {
        var text = fragment.Built.Type("String");
        text.Modifiers = Public with { IsIntrinsic = true, IsReadonly = true };
        var frozen = fragment.Class("Frozen");
        frozen.Modifiers = Public with { IsReadonly = true };
        var named = new EnumType("Named", "Refusal", new Scope(null), null, ParsedSyntax.Parse("enum Named : string { A = \"a\", B = \"b\" }", MistParser.WithPositions.ParseEnumDeclaration)) { UnderlyingType = text, Modifiers = Public };
        named.MembersList.AddRange([new EnumMember("A", false, Literal(text, "a")), new EnumMember("B", false, Literal(text, "b"))]);
        var overFrozen = new EnumType("OverFrozen", "Refusal", new Scope(null), null, ParsedSyntax.Parse("enum OverFrozen : Frozen { A = new Frozen() }", MistParser.WithPositions.ParseEnumDeclaration)) { UnderlyingType = frozen, Modifiers = Public };
        overFrozen.MembersList.Add(new EnumMember("A", false, new NewExpression(Node(), frozen, [], null, [], null)));
        fragment.Types.AddRange([named, overFrozen]);

        Assert.Empty(fragment.Run(new DeclarationShapeAnalyzer()));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Keeper")]
    [InlineData("Inner")]
    [InlineData("Heir")]
    public void InitializerPatternAndIndexerRespectTheCallerDomain(string caller)
    {
        Int.Modifiers = Public with { IsIntrinsic = true, IsReadonly = true };
        var keeper = fragment.Class("Keeper");
        var heir = fragment.Class("Heir");
        heir.BaseType = keeper;
        fragment.Owner = caller switch { "Inner" => fragment.Class("Inner", keeper), "Heir" => heir, _ => keeper };
        var receiver = caller == "Heir" ? heir : keeper;
        var hidden = Public with { Accessibility = Accessibility.Private };
        var field = new Field("hidden", Int, OwnershipKind.Unrestricted, hidden) { DeclaringType = keeper, DeclarationNode = Node(10) };
        var tucked = new Property("Tucked", Int, hidden)
        {
            DeclaringType = keeper,
            DeclarationNode = Node(15),
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        var guarded = new Property("Guarded", Int, Public with { Accessibility = Accessibility.Protected })
        {
            DeclaringType = keeper,
            DeclarationNode = Node(20),
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        keeper.FieldsList.Add(field);
        keeper.PropertiesList.AddRange([tucked, guarded]);
        Assert.Empty(fragment.Run(new DefaultabilityAnalyzer()));

        var members = new List<(string Name, LookupResult Member)>();
        if(caller != "Heir")
        {
            members.Add(("hidden", new FieldResult(field, keeper, [])));
            members.Add(("Tucked", new PropertyResult(tucked, keeper, [])));
            var indexer = new Indexer(Int, [new Parameter("slot", Int)], hidden) { DeclaringType = keeper, Getter = new PropertyAccessor() };
            fragment.Root = new IndexExpression(Node(25), HandBuiltRefinements.Local(keeper), Literal(Int, 0), Int) { Indexer = indexer };
            Assert.Empty(fragment.Run(new AccessibilityAnalyzer()));
        }

        if(caller != "Inner")
        {
            members.Add(("Guarded", new PropertyResult(guarded, keeper, [])));
            fragment.Root = new NewExpression(Node(30), receiver, [], null,
                [.. members.Select(m => new ObjectInitializerAssignment(Node(31), m.Name, Literal(Int, 1), Int, member: m.Member))], []);
            Assert.Empty(fragment.Run(new AccessibilityAnalyzer()));
        }

        var constant = new ComparisonPattern(Node(), Int, ComparisonKind.Equal, Literal(Int, 1));
        var pattern = new PropertyPattern(Node(), receiver,
            [.. members.Select(m => new PropertySubpattern(Node(35), m.Name, constant, Int, m.Member))]);
        fragment.Root = pattern;
        Assert.False(PatternAnalyzer.MatchesNothing(fragment.Built.Interner.Emitted, pattern, receiver));
        Assert.Empty(fragment.Run(new AccessibilityAnalyzer()));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("private")]
    [InlineData("nested")]
    [InlineData("protected")]
    [InlineData("internal")]
    public void RefinementDoesNotOutreachItsField(string site)
    {
        var gauge = fragment.Class("Gauge");
        var access = site switch { "protected" => Accessibility.Protected, "internal" => Accessibility.Internal, _ => Accessibility.Private };
        var field = new Field(site == "internal" ? "shared" : "level", Int, OwnershipKind.Unrestricted,
            Public with { Accessibility = access, IsReadonly = true })
        { DeclaringType = gauge };
        gauge.FieldsList.Add(field);
        var wider = fragment.Class("Wider");
        wider.BaseType = gauge;
        var input = site == "protected" ? wider : gauge;
        RefinedType refinement(string? name)
        {
            var comparison = new ComparisonPattern(Node(), Int, ComparisonKind.LessThan, Literal(Int, 3L));
            var read = new PropertySubpattern(Node(30), field.Name, comparison, Int, new FieldResult(field, gauge, []));
            return HandBuiltRefinements.RefinePattern(input, new PropertyPattern(Node(), input, [read]), name);
        }

        if(site == "private")
        {
            var parameter = new Parameter("gauge", refinement(name: null));
            gauge.MethodsList.Add(new Method("Take", Int, [parameter], Public with { Accessibility = access, IsStatic = true })
            {
                DeclaringType = gauge,
                DeclarationNode = Node(20),
            });
        }

        var parent = site switch
        {
            "nested" => fragment.Class("Inner", gauge, Accessibility.Private),
            "internal" => null,
            _ => input,
        };
        _ = fragment.Alias("Low", refinement("Low"), parent, site == "nested" ? Accessibility.Public : access);

        Assert.Empty(fragment.Run(new AccessibilityAnalyzer()));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("own")]
    [InlineData("peer")]
    [InlineData("derived")]
    [InlineData("generic")]
    public void ATypeNamedInsideItsDomain_IsAdmitted(string site)
    {
        var keeper = fragment.Class(site == "generic" ? "Box<>" : "Keeper");
        var hidden = fragment.Class("Hidden", keeper, Accessibility.Private);
        static void admitted(DeclaredType named, MistType caller)
        {
            Assert.Null(AccessibilityAnalyzer.DecideNaming(new TypeNaming(named, Node(30), caller, caller.Assembly)));
        }

        switch(site)
        {
            case "own":
                admitted(hidden, keeper);
                admitted(fragment.Alias("Count", Int, keeper, Accessibility.Private), keeper);
                admitted(new EnumType("Mode", "Refusal", keeper.Scope, keeper, null) { Modifiers = Public with { Accessibility = Accessibility.Private } }, keeper);
                var pack = fragment.Class("Pack<>", keeper, Accessibility.Private);
                Parameter(pack, pack.Scope, "Ts").PackKind = TypePackKind.Unbracketed;
                admitted(pack, keeper);
                admitted(fragment.Class("Twin", keeper, Accessibility.Private), keeper);
                break;
            case "peer":
                var peer = fragment.Class("Peer", keeper);
                admitted(hidden, peer);
                admitted(fragment.Class("Tiny", peer, Accessibility.Private), peer);
                break;
            case "derived":
                var shared = fragment.Class("Shared", keeper, Accessibility.Protected);
                var heir = fragment.Class("Heir");
                heir.BaseType = keeper;
                admitted(shared, heir);
                admitted(shared, fragment.Class("Inner", heir));
                break;
            case "generic":
                _ = Parameter(keeper, keeper.Scope, "T");
                admitted(hidden, keeper);
                break;
        }
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Keeper")]
    [InlineData("Peer")]
    public void PrivateMembersMayExposeAPrivateNestedType(string holder)
    {
        var keeper = fragment.Class("Keeper");
        var hidden = fragment.Class("Hidden", keeper, Accessibility.Private);
        var owner = holder == "Keeper" ? keeper : fragment.Class("Peer", keeper);
        var optional = new UnionType([hidden, fragment.Built.Type("Void")]);
        var modifiers = Public with { Accessibility = Accessibility.Private };
        owner.FieldsList.Add(new Field("kept", optional, OwnershipKind.Unrestricted, modifiers)
        {
            DeclaringType = owner,
            DeclarationNode = Node(20),
        });

        if(owner == keeper)
        {
            keeper.MethodsList.Add(new Method("Make", hidden, [], modifiers with { IsStatic = true })
            {
                DeclaringType = keeper,
                DeclarationNode = Node(30),
            });
        }

        Assert.Empty(fragment.Run(new AccessibilityAnalyzer()));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void DerivedClassMayUseAProtectedTypeInPrivateDeclarations()
    {
        var keeper = fragment.Class("Keeper");
        var shared = fragment.Class("Shared", keeper, Accessibility.Protected);
        var heir = fragment.Class("Heir");
        heir.BaseType = keeper;
        var own = fragment.Class("Own", heir, Accessibility.Private);
        own.BaseType = shared;
        heir.MethodsList.Add(new Method("Take", Int, [new Parameter("s", shared)], Public with { Accessibility = Accessibility.Private })
        {
            DeclaringType = heir,
            DeclarationNode = Node(20),
        });

        Assert.Empty(fragment.Run(new AccessibilityAnalyzer()));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ClonedBodyNamesPrivateTypeInItsOriginalOwner()
    {
        var keeper = fragment.Class("Keeper");
        var hidden = fragment.Class("Hidden", keeper, Accessibility.Private);
        var wrap = fragment.Class("Wrap");
        wrap.CloneSource = keeper;
        wrap.CloneSourceType = keeper;
        wrap.NewtypeDeclaration = ParsedSyntax.Parse("type Wrap = new Keeper;", MistParser.WithPositions.ParseNewtypeDeclaration);
        fragment.Namings.Add(new TypeNaming(hidden, Node(30), keeper, keeper.Assembly));

        Assert.Empty(fragment.Run(new AccessibilityAnalyzer()));
        Assert.Empty(fragment.Run(new DeclarationShapeAnalyzer()));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(Accessibility.Internal, Accessibility.Public)]
    [InlineData(Accessibility.Public, Accessibility.Private)]
    public void InternalTypeMayBeExposedWithinItsDomain(Accessibility container, Accessibility member)
    {
        var unmarked = fragment.Class("Unmarked", access: Accessibility.Internal);
        var owner = fragment.Class("Exposes", access: container);
        var modifiers = Public with { Accessibility = member };
        owner.FieldsList.Add(new Field("holder", unmarked, OwnershipKind.Unrestricted, modifiers) { DeclaringType = owner, DeclarationNode = Node(20) });
        owner.MethodsList.Add(new Method("Make", unmarked, [], modifiers) { DeclaringType = owner, DeclarationNode = Node(30) });

        Assert.Empty(fragment.Run(new AccessibilityAnalyzer()));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void InternalNamesAreBlockedOnlyOutsideTheirAssembly()
    {
        var unmarked = fragment.Class("Unmarked", access: Accessibility.Internal);
        var mine = fragment.Class("Mine", fragment.Class("Keeper"), Accessibility.Internal);
        foreach(var type in new[] { unmarked, mine })
        {
            Assert.Null(AccessibilityAnalyzer.DecideNaming(new TypeNaming(type, Node(), fragment.Class("Caller" + type.Name), type.Assembly)));
            Assert.Null(AccessDomains.Blocking(null, type.Assembly, type));
            Assert.Same(type, AccessDomains.Blocking(null, MistAssembly.Ambient, type));
        }
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("class")]
    [InlineData("alias")]
    [InlineData("qualifier")]
    [InlineData("qualified-namespace")]
    [InlineData("dependent-domain")]
    public void InternalLibraryTypeIsRefusedWhereNamed(string site)
    {
        var caller = fragment.Class("Measured");
        var alias = site is "alias" or "dependent-domain";
        DeclaredType named = alias
            ? fragment.Alias("Small", Int, access: Accessibility.Internal)
            : new ClassType(site == "qualified-namespace" ? "Hush" : "Secret", site == "qualified-namespace" ? "Hushed" : "Probe",
                new Scope(null), null, ParsedSyntax.Parse(site == "qualified-namespace" ? "internal class Hush { }" : "internal class Secret { }",
                    MistParser.WithPositions.ParseTypeDeclaration))
            { Modifiers = Public with { Accessibility = Accessibility.Internal } };
        named.Assembly = library;
        fragment.Namings.Add(new TypeNaming(named, Node(30), caller, caller.Assembly));
        if(site == "dependent-domain")
        {
            var n = Parameter(caller, caller.Scope, "N");
            n.IsDependent = true;
            n.Domain = named;
        }
        else if(site is "qualifier" or "qualified-namespace")
        {
            fragment.Owner = caller;
            fragment.Root = StaticCall((ClassType)named, "Make", Accessibility.Public);
        }

        var finding = Assert.Single(fragment.Run(new AccessibilityAnalyzer()));
        Assert.Equal("MIST0160", finding.Number.Value);
        Assert.Equal(31, finding.Position().Start.Column);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ATypeOutOfReachAtTwoLevels_IsNamedAtTheOutermost()
    {
        var vault = fragment.Class("Vault", fragment.Class("Keeper"), Accessibility.Private);
        var box = fragment.Class("Box", vault, Accessibility.Private);
        fragment.Namings.Add(new TypeNaming(box, Node(30), fragment.Class("Probe"), MistAssembly.Synthetic));

        var finding = Assert.Single(fragment.Run(new AccessibilityAnalyzer()));
        Assert.Equal("MIST0160", finding.Number.Value);
        Assert.Equal(31, finding.Position().Start.Column);
        Assert.Equal("The type 'Keeper.Vault' is inaccessible here: private types are accessible only within the declaring type.", finding.Message);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void InternalLibraryMethodIsRefusedAtTheCall()
    {
        var open = fragment.Class("Open");
        open.Assembly = library;
        fragment.Owner = fragment.Class("Probe");
        fragment.Root = StaticCall(open, "Quiet", Accessibility.Internal);

        var finding = Assert.Single(fragment.Run(new AccessibilityAnalyzer()));
        Assert.Equal("MIST0159", finding.Number.Value);
        Assert.Equal(41, finding.Position().Start.Column);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void PublicLibraryNamesAndCallsAreAdmitted()
    {
        var open = fragment.Class("Open");
        var heard = fragment.Class("Heard");
        open.Assembly = heard.Assembly = library;
        fragment.Owner = fragment.Class("Probe");
        fragment.Namings.Add(new TypeNaming(open, Node(20), fragment.Owner, MistAssembly.Synthetic));
        fragment.Namings.Add(new TypeNaming(heard, Node(30), fragment.Owner, MistAssembly.Synthetic));
        fragment.Root = new NewExpression(Node(35), open, [], null, [], null);
        Assert.Empty(fragment.Run(new AccessibilityAnalyzer()));
        fragment.Root = StaticCall(heard, "Make", Accessibility.Public);

        Assert.Empty(fragment.Run(new AccessibilityAnalyzer()));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void PrivateReadReportsOnceUnlessTheReceiverFailed(bool failed)
    {
        var owner = fragment.Class("Owner");
        fragment.Owner = fragment.Class("Probe");
        var secret = new Field("secret", Int, OwnershipKind.Unrestricted, Public with { Accessibility = Accessibility.Private }) { DeclaringType = owner };
        Expression receiver = failed ? new ErrorExpression(Node()) : HandBuiltRefinements.Local(owner);
        fragment.Root = new MemberAccessExpression(Node(30), receiver, "secret", failed ? ErrorType.Instance : Int,
            member: failed ? null : new FieldResult(secret, owner, []), isFailed: failed);

        var findings = fragment.Run(new AccessibilityAnalyzer());
        if(failed)
        {
            Assert.Empty(findings);
        }
        else
        {
            var finding = Assert.Single(findings);
            Assert.Equal("MIST0159", finding.Number.Value);
            Assert.Equal(31, finding.Position().Start.Column);
        }
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Outsider", "open", Accessibility.Public)]
    [InlineData("Outsider", "shared", Accessibility.Internal)]
    [InlineData("Nested", "secret", Accessibility.Private)]
    [InlineData("Nested", "guarded", Accessibility.Protected)]
    [InlineData("Inner", "guarded", Accessibility.Protected)]
    public void ExplicitFieldReadUsesTheCallersAccessDomain(string caller, string name, Accessibility access)
    {
        var owner = fragment.Class("Owner");
        var receiver = owner;
        if(caller == "Inner")
        {
            receiver = fragment.Class("Derived");
            receiver.BaseType = owner;
        }

        fragment.Owner = fragment.Class(caller, caller == "Outsider" ? null : receiver);
        var field = new Field(name, Int, OwnershipKind.Unrestricted, Public with { Accessibility = access }) { DeclaringType = owner };
        fragment.Root = new MemberAccessExpression(Node(30), HandBuiltRefinements.Local(receiver), name, Int,
            member: new FieldResult(field, owner, []));

        Assert.Empty(fragment.Run(new AccessibilityAnalyzer()));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Owner", "secret", Accessibility.Private)]
    [InlineData("Owner", "guarded", Accessibility.Protected)]
    [InlineData("Derived", "guarded", Accessibility.Protected)]
    public void BareFieldReadUsesTheEnclosingType(string caller, string name, Accessibility access)
    {
        var owner = fragment.Class("Owner");
        fragment.Owner = owner;
        if(caller == "Derived")
        {
            var derived = fragment.Class("Derived");
            derived.BaseType = owner;
            fragment.Owner = derived;
        }

        var field = new Field(name, Int, OwnershipKind.Unrestricted, Public with { Accessibility = access }) { DeclaringType = owner };
        fragment.Root = new FieldReferenceExpression(Node(30), field);

        Assert.Empty(fragment.Run(new AccessibilityAnalyzer()));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void DeclaringTypeMayCallItsPrivateStaticMethodByName()
    {
        var owner = fragment.Class("Owner");
        var hidden = new Method("Hidden", Int, [], Public with { IsStatic = true, Accessibility = Accessibility.Private })
        {
            DeclaringType = owner,
        };
        fragment.Owner = owner;
        fragment.Root = new InvocationExpression(Node(30), new MethodReferenceExpression(Node(), hidden), [], Int, hidden, []);

        Assert.Empty(fragment.Run(new AccessibilityAnalyzer()));
    }

    private InvocationExpression StaticCall(ClassType type, string name, Accessibility access)
    {
        var method = new Method(name, Int, [], Public with { IsStatic = true, Accessibility = access }) { DeclaringType = type };
        return new InvocationExpression(Node(40), new TypeReferenceExpression(Node(), type), [], Int, method, []);
    }
}