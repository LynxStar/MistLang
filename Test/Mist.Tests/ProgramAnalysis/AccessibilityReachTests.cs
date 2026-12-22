using Mist.Generated;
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

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class AccessibilityReachTests
{
    [Theory]
    [InlineData("base abstract", Accessibility.Internal, true)]
    [InlineData("base abstract", Accessibility.Public, false)]
    [InlineData("type constraint", Accessibility.Internal, true)]
    [InlineData("type constraint", Accessibility.Public, false)]
    [InlineData("alias constraint", Accessibility.Internal, true)]
    [InlineData("alias constraint", Accessibility.Public, false)]
    [InlineData("method constraint", Accessibility.Internal, true)]
    [InlineData("method constraint", Accessibility.Public, false)]
    [InlineData("constructor constraint", Accessibility.Internal, true)]
    [InlineData("constructor constraint", Accessibility.Public, false)]
    [InlineData("associated type bound", Accessibility.Internal, true)]
    [InlineData("associated type bound", Accessibility.Public, false)]
    [InlineData("indexer parameter", Accessibility.Internal, true)]
    [InlineData("indexer parameter", Accessibility.Public, false)]
    [InlineData("extension method parameter", Accessibility.Internal, true)]
    [InlineData("extension method parameter", Accessibility.Public, false)]
    [InlineData("extension property", Accessibility.Internal, true)]
    [InlineData("extension property", Accessibility.Public, false)]
    public void ASignatureExposesOnlyTypesAsAccessibleAsItself(string position, Accessibility access, bool refused)
    {
        var fragment = new DeclarationFragments();
        var integer = fragment.Built.Type("Int32");
        var owner = fragment.Class("Exposes");
        var hidden = fragment.Class("Hidden", access: access);

        switch(position)
        {
            case "base abstract":
                Abstract(fragment, "IOpen", Accessibility.Public).BaseAbstractTypes.Add(Abstract(fragment, "IHidden", access));
                break;
            case "type constraint":
                DeclarationFragments.Parameter(owner, owner.Scope, "T").ConstraintsList.Add(new TypeConstraint(hidden));
                break;
            case "alias constraint":
                var alias = fragment.Alias("Pair", integer);
                DeclarationFragments.Parameter(alias, alias.Scope, "T").ConstraintsList.Add(new TypeConstraint(hidden));
                break;
            case "associated type bound":
                var holder = Abstract(fragment, "IHolder", Accessibility.Public);
                var slot = new TypeSlot("Item", 0, holder.Scope, holder);
                slot.ConstraintsList.Add(new TypeConstraint(hidden));
                holder.TypeSlotsList.Add(slot);
                break;
            case "constructor constraint":
                DeclarationFragments.Parameter(owner, owner.Scope, "T").ConstraintsList.Add(new ConstructorConstraint([hidden]));
                break;
            case "extension method parameter":
            case "extension property":
                var body = HandBuiltModel.Block();
                var block = new ExtensionBlock("self", "Refusal", new Scope(null), null) { ResolvedReceiverType = integer };
                fragment.Extensions.Add(block);
                fragment.Root = body;

                if(position == "extension property")
                {
                    block.PropertiesList.Add(new Property("Shown", hidden, DeclarationFragments.Public)
                    {
                        DeclarationNode = HandBuiltModel.Node(30),
                        Getter = new PropertyAccessor { Body = body },
                    });
                }
                else
                {
                    block.MethodsList.Add(new Method("Take", integer, [new Parameter("item", hidden)], DeclarationFragments.Public)
                    {
                        DeclarationNode = HandBuiltModel.Node(30),
                        Body = body,
                    });
                }

                break;
            case "method constraint":
                var method = DeclarationFragments.Method(owner, "Generic", integer);
                DeclarationFragments.Parameter(method, method.Scope!, "T").ConstraintsList.Add(new TypeConstraint(hidden));
                break;
            default:
                owner.IndexersList.Add(new Indexer(integer, [new Parameter("key", hidden)], DeclarationFragments.Public)
                {
                    DeclaringType = owner,
                    DeclarationNode = HandBuiltModel.Node(30),
                });
                break;
        }

        Expect(fragment, refused ? "MIST0161" : null);
    }

    [Theory]
    [InlineData("field", true)]
    [InlineData("field", false)]
    [InlineData("property", true)]
    [InlineData("property", false)]
    public void AnInheritedInternalMemberNamedAloneStaysInItsAssembly(string kind, bool otherAssembly)
    {
        var fragment = new DeclarationFragments();
        var integer = fragment.Built.Type("Int32");
        var assembly = otherAssembly ? new MistAssembly("Lib", MistAssemblyKind.Reference) : MistAssembly.Synthetic;
        var widget = new ClassType("Widget", "Lib", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Assembly = assembly,
            Modifiers = DeclarationFragments.Public,
        };
        var modifiers = DeclarationFragments.Public with { Accessibility = Accessibility.Internal };
        var derived = fragment.Class("Sub");
        derived.BaseType = widget;
        fragment.Owner = derived;
        fragment.Root = kind == "field"
            ? new FieldReferenceExpression(HandBuiltModel.Node(30),
                new Field("inner", integer, OwnershipKind.Unrestricted, modifiers) { DeclaringType = widget })
            : new PropertyReferenceExpression(HandBuiltModel.Node(30),
                new Property("Inner", integer, modifiers) { DeclaringType = widget, Getter = new PropertyAccessor { IsAuto = true } });

        Expect(fragment, otherAssembly ? "MIST0159" : null);
    }

    [Theory]
    [InlineData("method", Accessibility.Private, false, true)]
    [InlineData("method", Accessibility.Protected, false, true)]
    [InlineData("method", Accessibility.Internal, false, false)]
    [InlineData("method", Accessibility.Internal, true, true)]
    [InlineData("method", Accessibility.Public, true, false)]
    [InlineData("property", Accessibility.Private, false, true)]
    [InlineData("property", Accessibility.Public, false, false)]
    public void AWithBlockMapsOnlyMembersItCanReach(string kind, Accessibility access, bool otherAssembly, bool refused)
    {
        var fragment = new DeclarationFragments();
        var integer = fragment.Built.Type("Int32");
        var safe = fragment.Class("Safe");
        var open = Abstract(fragment, "IOpen", Accessibility.Public);
        var modifiers = DeclarationFragments.Public with { Accessibility = access };
        MemberMapping mapping = kind == "method"
            ? new MethodMapping(new Method("Reveal", integer, [], modifiers) { DeclaringType = safe }, DeclarationFragments.Method(open, "Open", integer), open)
            : new PropertyMapping(new Property("Code", integer, modifiers) { DeclaringType = safe },
                new Property("Open", integer, DeclarationFragments.Public) { DeclaringType = open }, open);
        safe.ConformancesList.Add(new ConformanceDeclaration(safe, open, "Refusal", [mapping], [], HandBuiltModel.Node(30))
        {
            Assembly = otherAssembly ? new MistAssembly("App", MistAssemblyKind.Self) : safe.Assembly,
        });

        Expect(fragment, refused ? "MIST0159" : null);
    }

    [Theory]
    [InlineData("field", "sibling", true)]
    [InlineData("field", "declaring", true)]
    [InlineData("field", "own", false)]
    [InlineData("field", "derived", false)]
    [InlineData("field", "constrained", false)]
    [InlineData("property", "sibling", true)]
    [InlineData("method", "sibling", true)]
    [InlineData("method", "own", false)]
    [InlineData("indexer", "sibling", true)]
    [InlineData("indexer", "own", false)]
    [InlineData("initializer", "sibling", true)]
    [InlineData("initializer", "own", false)]
    [InlineData("pattern", "sibling", true)]
    [InlineData("pattern", "own", false)]
    [InlineData("method group", "sibling", true)]
    [InlineData("method group", "own", false)]
    [InlineData("static field", "sibling", false)]
    public void AProtectedMemberIsReachedThroughTheDerivedTypeAlone(string use, string through, bool refused)
    {
        var fragment = new DeclarationFragments();
        var account = fragment.Class("Account");
        var thief = Derived(fragment, "Thief", account);
        fragment.Owner = thief;
        IMistType receiver = through switch
        {
            "sibling" => Derived(fragment, "Vault", account),
            "declaring" => account,
            "derived" => Derived(fragment, "Pupil", thief),
            "constrained" => Constrained(thief),
            _ => thief,
        };
        fragment.Root = ProtectedUse(fragment, use, account, receiver);

        Expect(fragment, refused ? "MIST0159" : null);
    }

    [Theory]
    [InlineData("sibling", true)]
    [InlineData("own", false)]
    public void ARefinementReadsAProtectedMemberThroughTheDerivedTypeAlone(string through, bool refused)
    {
        var fragment = new DeclarationFragments();
        var account = fragment.Class("Account");
        var thief = Derived(fragment, "Thief", account);
        var refines = through == "own" ? thief : Derived(fragment, "Vault", account);
        var refined = HandBuiltModel.Refined(refines, "Rich");
        refined.Predicate = (PropertyPattern)ProtectedUse(fragment, "pattern", account, refines);
        _ = fragment.Alias("Rich", refined, thief, Accessibility.Private);

        Expect(fragment, refused ? "MIST0159" : null);
    }

    [Fact]
    public void ANestedTypeReachesAProtectedMemberThroughItsEnclosingDerivation()
    {
        var fragment = new DeclarationFragments();
        var account = fragment.Class("Account");
        var vault = Derived(fragment, "Vault", account);
        fragment.Owner = fragment.Class("Key", vault);
        fragment.Root = ProtectedUse(fragment, "field", account, vault);

        Expect(fragment, null);
    }

    [Theory]
    [InlineData("derived", true)]
    [InlineData("declaring", false)]
    [InlineData("nested", false)]
    public void AProtectedConstructorIsCreatedWithOnlyInsideItsDeclaringType(string site, bool refused)
    {
        var fragment = new DeclarationFragments();
        var token = fragment.Class("Token");
        var constructor = new Constructor("Token", token, [], DeclarationFragments.Public with { Accessibility = Accessibility.Protected })
        {
            DeclaringType = token,
        };
        token.ConstructorsList.Add(constructor);
        fragment.Owner = site switch
        {
            "derived" => Derived(fragment, "Forger", token),
            "nested" => fragment.Class("Mint", token),
            _ => token,
        };
        fragment.Root = new NewExpression(HandBuiltModel.Node(30), token, [], constructor, [], []);

        Expect(fragment, refused ? "MIST0159" : null);
    }

    [Theory]
    [InlineData(Accessibility.Internal, false, "MIST0159")]
    [InlineData(Accessibility.Public, false, "MIST0160")]
    [InlineData(Accessibility.Internal, true, "MIST0160")]
    public void AnExtensionUseOutsideItsReachIsReportedOnce(Accessibility access, bool named, string number)
    {
        var fragment = new DeclarationFragments();
        var hidden = fragment.Class("Hidden", access: Accessibility.Internal);
        hidden.Assembly = new MistAssembly("Lib", MistAssemblyKind.Reference);
        var block = new ExtensionBlock("self", "Lib", new Scope(null), new ExtensionBlockDeclarationNode()) { ResolvedReceiverType = hidden };
        var method = new Method("Peek", hidden, [], DeclarationFragments.Public with { Accessibility = access }) { DeclaringBlock = block };
        fragment.Root = new FunctionReferenceExpression(HandBuiltModel.Node(30), new ThisExpression(HandBuiltModel.Node(), hidden), method, hidden);

        if(named)
        {
            fragment.Namings.Add(new TypeNaming(hidden, HandBuiltModel.Node(40), null, MistAssembly.Synthetic));
        }

        Expect(fragment, number);
    }

    [Theory]
    [InlineData("method group", Accessibility.Internal, Accessibility.Internal, "MIST0159")]
    [InlineData("method group", Accessibility.Public, Accessibility.Internal, "MIST0159")]
    [InlineData("call", Accessibility.Internal, Accessibility.Internal, "MIST0159")]
    [InlineData("call", Accessibility.Public, Accessibility.Internal, "MIST0159")]
    [InlineData("property", Accessibility.Internal, Accessibility.Internal, "MIST0159")]
    [InlineData("property", Accessibility.Public, Accessibility.Internal, "MIST0159")]
    [InlineData("method group", Accessibility.Internal, Accessibility.Public, "MIST0161")]
    [InlineData("method group", Accessibility.Public, Accessibility.Public, "MIST0161")]
    public void AnExtensionUseOnAValueAlreadyRefusedAddsNoFinding(string use, Accessibility access, Accessibility source, string number)
    {
        var fragment = new DeclarationFragments();
        var library = new MistAssembly("Lib", MistAssemblyKind.Reference);
        var hidden = fragment.Class("Hidden", access: Accessibility.Internal);
        var api = fragment.Class("Api");
        hidden.Assembly = library;
        api.Assembly = library;
        var made = new Field("Made", hidden, OwnershipKind.Unrestricted, DeclarationFragments.Public with { Accessibility = source })
        {
            DeclaringType = api,
            DeclarationNode = HandBuiltModel.Node(20),
        };
        api.FieldsList.Add(made);
        var value = new MemberAccessExpression(HandBuiltModel.Node(30), new TypeReferenceExpression(HandBuiltModel.Node(), api), "Made", hidden,
            member: new FieldResult(made, api, []));
        var block = new ExtensionBlock("self", "Lib", new Scope(null), new ExtensionBlockDeclarationNode()) { ResolvedReceiverType = hidden };
        var modifiers = DeclarationFragments.Public with { Accessibility = access };
        var method = new Method("Peek", hidden, [], modifiers) { DeclaringBlock = block };
        var at = HandBuiltModel.Node(40);
        fragment.Root = use switch
        {
            "call" => new InvocationExpression(at, new MemberAccessExpression(HandBuiltModel.Node(), value, "Peek", hidden), [], hidden, method, []),
            "property" => new ExtensionPropertyAccessExpression(at, value, new Property("Size", hidden, modifiers), "Extensions", hidden) { Block = block },
            _ => new FunctionReferenceExpression(at, value, method, hidden),
        };

        Expect(fragment, number);
    }

    private static void Expect(DeclarationFragments fragment, string? number)
    {
        Assert.Equal(number is null ? [] : [number], fragment.Run(new AccessibilityAnalyzer()).Select(found => found.Number.Value));
    }

    private static AbstractType Abstract(DeclarationFragments fragment, string name, Accessibility access)
    {
        var type = fragment.Abstract(name);
        type.Modifiers = type.Modifiers with { Accessibility = access };
        return type;
    }

    private static ClassType Derived(DeclarationFragments fragment, string name, ClassType parent)
    {
        var type = fragment.Class(name);
        type.BaseType = parent;
        return type;
    }

    private static TypeParameter Constrained(ClassType bound)
    {
        var parameter = new TypeParameter("T", 0, bound.Scope, null);
        parameter.ConstraintsList.Add(new TypeConstraint(bound));
        return parameter;
    }

    private static object ProtectedUse(DeclarationFragments fragment, string use, ClassType declaring, IMistType through)
    {
        var integer = fragment.Built.Type("Int32");
        var isStatic = use == "static field";
        var modifiers = DeclarationFragments.Public with { Accessibility = Accessibility.Protected, IsStatic = isStatic };
        Expression receiver = isStatic
            ? new TypeReferenceExpression(HandBuiltModel.Node(), through)
            : new ThisExpression(HandBuiltModel.Node(), through);
        var field = new FieldResult(new Field("balance", integer, OwnershipKind.Unrestricted, modifiers) { DeclaringType = declaring }, declaring, []);
        var method = new Method("Peek", integer, [], modifiers) { DeclaringType = declaring };
        var at = HandBuiltModel.Node(30);

        return use switch
        {
            "method" => new InvocationExpression(HandBuiltModel.Node(),
                new MemberAccessExpression(at, receiver, "Peek", integer), [], integer, method, []),
            "method group" => new FunctionReferenceExpression(at, receiver, method, integer),
            "indexer" => new IndexExpression(at, receiver, HandBuiltModel.Literal(integer, 1L), integer)
            {
                Indexer = new Indexer(integer, [new Parameter("slot", integer)], modifiers) { DeclaringType = declaring },
            },
            "initializer" => new NewExpression(HandBuiltModel.Node(), through, [], null,
                [new ObjectInitializerAssignment(at, "balance", HandBuiltModel.Literal(integer, 5L), integer, member: field)], []),
            "pattern" => new PropertyPattern(HandBuiltModel.Node(), through,
                [new PropertySubpattern(at, "balance", new CatchAllPattern(HandBuiltModel.Node(), integer, null), integer, field)]),
            "property" => new MemberAccessExpression(at, receiver, "Limit", integer, member: new PropertyResult(
                new Property("Limit", integer, modifiers) { DeclaringType = declaring, Getter = new PropertyAccessor { IsAuto = true } }, declaring, [])),
            _ => new MemberAccessExpression(at, receiver, "balance", integer, member: field),
        };
    }
}