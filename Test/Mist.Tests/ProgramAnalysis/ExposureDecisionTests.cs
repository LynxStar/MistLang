using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ExposureDecisionTests
{
    [Theory]
    [InlineData("parameter type", Accessibility.Public, Accessibility.Internal, true)]
    [InlineData("parameter type", Accessibility.Public, Accessibility.Public, false)]
    [InlineData("parameter type", Accessibility.Internal, Accessibility.Internal, false)]
    [InlineData("parameter type", Accessibility.Private, Accessibility.Internal, false)]
    [InlineData("constraint type", Accessibility.Public, Accessibility.Internal, true)]
    [InlineData("constraint type", Accessibility.Public, Accessibility.Public, false)]
    [InlineData("constraint type", Accessibility.Internal, Accessibility.Internal, false)]
    [InlineData("return type", Accessibility.Public, Accessibility.Internal, true)]
    [InlineData("return type", Accessibility.Public, Accessibility.Public, false)]
    [InlineData("property type", Accessibility.Public, Accessibility.Internal, true)]
    [InlineData("property type", Accessibility.Public, Accessibility.Public, false)]
    [InlineData("property type", Accessibility.Internal, Accessibility.Internal, false)]
    public void AnExtensionMemberExposesOnlyTypesAsAccessibleAsItself(string position, Accessibility member, Accessibility exposed, bool refused)
    {
        var integer = HandBuiltModel.Class("Int32");
        var hidden = Hidden(exposed);
        var block = new ExtensionBlock("n", "Probe", new Scope(null), null) { ResolvedReceiverType = integer };
        var modifiers = new MemberModifiers { Accessibility = member };

        if(position == "property type")
        {
            block.PropertiesList.Add(new Property("Twice", hidden, modifiers) { DeclarationNode = HandBuiltModel.Node(20) });
        }
        else
        {
            var method = new Method("Twice", position == "return type" ? hidden : integer,
                position == "parameter type" ? [new Parameter("item", hidden)] : [], modifiers)
            {
                DeclarationNode = HandBuiltModel.Node(20),
            };

            if(position == "constraint type")
            {
                DeclarationFragments.Parameter(method, new Scope(null), "T").ConstraintsList.Add(new TypeConstraint(hidden));
            }

            block.MethodsList.Add(method);
        }

        Expect(Exposures.Of(block, hidden.Assembly), refused ? position : null, "Twice");
    }

    [Fact]
    public void AnExtensionMemberLeavesATypeItCannotReachToTheNamingRule()
    {
        var hidden = Hidden(Accessibility.Internal);
        var block = new ExtensionBlock("n", "Probe", new Scope(null), null) { ResolvedReceiverType = HandBuiltModel.Class("Int32") };
        block.MethodsList.Add(new Method("Twice", hidden, [], DeclarationFragments.Public) { DeclarationNode = HandBuiltModel.Node(20) });

        Expect(Exposures.Of(block, new MistAssembly("App", MistAssemblyKind.Self)), null, "Twice");
    }

    [Theory]
    [InlineData(Accessibility.Public, Accessibility.Internal, false, true)]
    [InlineData(Accessibility.Public, Accessibility.Internal, true, true)]
    [InlineData(Accessibility.Public, Accessibility.Public, false, false)]
    [InlineData(Accessibility.Internal, Accessibility.Internal, false, false)]
    public void AnAliasIsConstrainedOnlyByTypesAsAccessibleAsItself(Accessibility access, Accessibility constraint, bool byConstructor, bool refused)
    {
        var hidden = Hidden(constraint);
        var alias = new TypeAlias("Pair", "Probe", new Scope(null), null, DeclarationFragments.At<TypeAliasDeclarationNode>())
        {
            AliasedType = HandBuiltModel.Class("List"),
            Modifiers = DeclarationFragments.Public with { Accessibility = access },
        };
        DeclarationFragments.Parameter(alias, new Scope(null), "T").ConstraintsList.Add(
            byConstructor ? new ConstructorConstraint([hidden]) : new TypeConstraint(hidden));

        Expect(Exposures.Of(alias), refused ? "constraint type" : null, alias.Name);
    }

    [Theory]
    [InlineData(Accessibility.Protected, "a nested class", Accessibility.Protected, true)]
    [InlineData(Accessibility.Protected, "a nested class", Accessibility.Private, false)]
    [InlineData(Accessibility.Protected, "a private nested class", Accessibility.Protected, false)]
    [InlineData(Accessibility.Protected, "a protected nested class", Accessibility.Public, false)]
    [InlineData(Accessibility.Protected, "a nested derivation", Accessibility.Protected, false)]
    [InlineData(Accessibility.Protected, "a nested struct", Accessibility.Protected, false)]
    [InlineData(Accessibility.Protected, "the declaring class", Accessibility.Protected, false)]
    [InlineData(Accessibility.Private, "a private nested class", Accessibility.Public, false)]
    [InlineData(Accessibility.Private, "the declaring class", Accessibility.Private, false)]
    public void AMemberIsJudgedByTheClassItsProtectedLevelBelongsTo(Accessibility exposed, string holder, Accessibility member, bool refused)
    {
        var fragments = new DeclarationFragments();
        var bank = fragments.Class("Bank");
        var note = fragments.Class("Note", bank, exposed);
        ConcreteType account = holder switch
        {
            "the declaring class" => bank,
            "a nested struct" => new StructType("Account", "Refusal", new Scope(null), bank, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
            {
                Modifiers = DeclarationFragments.Public,
            },
            _ => fragments.Class("Account", bank, holder switch
            {
                "a private nested class" => Accessibility.Private,
                "a protected nested class" => Accessibility.Protected,
                _ => Accessibility.Public,
            }),
        };

        if(holder == "a nested derivation")
        {
            account.BaseType = bank;
        }

        account.FieldsList.Add(new Field("held", note, OwnershipKind.Unrestricted, DeclarationFragments.Public with { Accessibility = member })
        {
            DeclaringType = account,
            DeclarationNode = HandBuiltModel.Node(20),
        });

        Expect(Exposures.Of(account), refused ? "field type" : null, "held");
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void APrivateClassExposesAPrivateTypeOnlyWhereBothBelongToOneClass(bool siblings, bool refused)
    {
        var fragments = new DeclarationFragments();
        var bank = fragments.Class("Bank");
        var account = fragments.Class("Account", bank, Accessibility.Private);
        var note = fragments.Class("Note", siblings ? bank : account, Accessibility.Private);
        _ = DeclarationFragments.Method(account, "Read", note);

        Expect(Exposures.Of(account), refused ? "return type" : null, "Read");
    }

    [Theory]
    [InlineData(Accessibility.Public, Accessibility.Private, "a copy", true)]
    [InlineData(Accessibility.Public, Accessibility.Private, "a called clone", true)]
    [InlineData(Accessibility.Public, Accessibility.Private, "an uncalled clone", false)]
    [InlineData(Accessibility.Public, Accessibility.Private, "nothing", false)]
    [InlineData(Accessibility.Private, Accessibility.Private, "a copy", false)]
    [InlineData(Accessibility.Public, Accessibility.Public, "a copy", false)]
    public void ANewtypeExposesItsSourceOnlyThroughAConversionThatIsWritten(Accessibility access, Accessibility exposed, string converts, bool refused)
    {
        var fragments = new DeclarationFragments();
        var bank = fragments.Class("Bank");
        var note = fragments.Class("Note", bank, exposed);
        var clone = fragments.Class("Nt", bank, access);
        clone.NewtypeDeclaration = DeclarationFragments.At<NewtypeDeclarationNode>();
        clone.CloneSource = note;
        clone.CloneSourceType = note;

        if(converts != "nothing")
        {
            clone.CastOperatorsList.Add(new CastOperator(note, new Parameter("value", clone), isImplicit: false, DeclarationFragments.Public)
            {
                CopiesClone = converts == "a copy",
                ClonesThrough = converts == "a copy" ? null : DeclarationFragments.Method(note, "Clone", note),
                IsCalled = converts == "a called clone",
            });
        }

        var found = Exposures.Of(clone).Where(exposure => exposure.IsRefused).ToList();

        Expect(found, refused ? "source type" : null, "Nt");
        Assert.All(found, exposure => Assert.Same(clone.NewtypeDeclaration, exposure.By.At));
    }

    [Theory]
    [InlineData(Accessibility.Protected, Accessibility.Private, false)]
    [InlineData(Accessibility.Public, Accessibility.Private, true)]
    [InlineData(Accessibility.Public, Accessibility.Protected, true)]
    public void ANewtypeProtectedInAStructMayStandOverThatStructsPrivateType(Accessibility access, Accessibility exposed, bool refused)
    {
        var holder = new StructType("Holder", "Refusal", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()) { Modifiers = DeclarationFragments.Public };
        var note = new StructType("Note", "Refusal", new Scope(null), holder, null) { Modifiers = DeclarationFragments.Public with { Accessibility = exposed } };
        var clone = new StructType("Nt", "Refusal", new Scope(null), holder, null)
        {
            Modifiers = DeclarationFragments.Public with { Accessibility = access },
            NewtypeDeclaration = DeclarationFragments.At<NewtypeDeclarationNode>(),
            CloneSource = note,
            CloneSourceType = note,
        };
        clone.CastOperatorsList.Add(new CastOperator(note, new Parameter("value", clone), isImplicit: true, DeclarationFragments.Public) { CopiesClone = true });

        Expect(Exposures.Of(clone), refused ? "source type" : null, "Nt");
    }

    private static ClassType Hidden(Accessibility access)
    {
        var hidden = HandBuiltModel.Class("Hidden");
        hidden.Modifiers = DeclarationFragments.Public with { Accessibility = access };
        return hidden;
    }

    private static void Expect(IEnumerable<Exposure> exposures, string? position, string by)
    {
        Assert.Equal(position is null ? [] : [(position, by)], exposures.Where(found => found.IsRefused).Select(found => (found.Position, found.By.Name)));
    }
}