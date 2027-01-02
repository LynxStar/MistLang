using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class ReceiverClauseTests
{
    private const string OwnedRemedy = "write 'with owned', 'with borrowed', 'with frozen' or 'with readonly ref', or remove the clause";
    private const string UnownedRemedy = "on a type that is not owned remove the clause, or write 'with readonly ref' for a member that only reads 'this'";

    private readonly ClassType box = HandBuiltModel.Class("Box");
    private readonly Steps steps = new();

    [Theory]
    [InlineData(false, false, OwnershipKind.Borrowed, "borrow frozen live")]
    [InlineData(true, false, OwnershipKind.Borrowed, "borrow frozen live")]
    [InlineData(false, false, OwnershipKind.Frozen, "frozen live")]
    [InlineData(false, false, OwnershipKind.Owned, "")]
    [InlineData(false, false, OwnershipKind.Unrestricted, "")]
    [InlineData(false, false, OwnershipKind.ReadonlyRef, "")]
    [InlineData(true, true, OwnershipKind.Unrestricted, "live")]
    [InlineData(false, true, OwnershipKind.Unrestricted, "")]
    [InlineData(true, false, OwnershipKind.Unrestricted, "")]
    [InlineData(true, true, OwnershipKind.Borrowed, "")]
    [InlineData(true, true, OwnershipKind.Frozen, "")]
    public void AParameterLendsOnlyWhatItWasGiven(bool isReadonly, bool isRef, OwnershipKind ownership, string admitted)
    {
        foreach(var (clause, mode) in new[]
        {
            ("borrow", OwnershipKind.Borrowed), ("frozen", OwnershipKind.Frozen), ("live", OwnershipKind.ReadonlyRef), ("keep", OwnershipKind.Unrestricted),
        })
        {
            var input = Input(new ParameterModifier(isReadonly, isRef, ownership));
            steps.Events.Clear();

            _ = ReceiverClauses.Bind(Method("void Keep(Value a)"), [Capture(clause)], default, [input], box, steps, TypeReading.Instance);

            var expected = admitted.Split(' ').Contains(clause);
            Assert.Equal(expected ? $"retain:a:{mode}" : "capture:a", Assert.Single(steps.Events));
            Assert.Equal(expected ? mode : OwnershipKind.Unrestricted, input.RetainedOwnership);
        }
    }

    [Theory]
    [InlineData("class", "Keep(Value a)", true)]
    [InlineData("struct", "Keep(Value a)", true)]
    [InlineData("abstract", "Keep(Value a)", true)]
    [InlineData("extension", "Keep(Value a)", false)]
    [InlineData("class", "static Keep(Value a)", false)]
    [InlineData("class", "async Keep(Value a)", false)]
    [InlineData("class", "Keep(params Value a)", false)]
    [InlineData("class", "Keep(Value b)", false)]
    public void ACaptureNeedsASynchronousInstanceMemberAndAWholeParameterOfItsName(string host, string signature, bool expected)
    {
        var words = signature.Split(' ', '(', ')');
        var input = Input(new ParameterModifier(false, false, OwnershipKind.Borrowed), signature.Contains('b') ? "b" : "a", words.Contains("params"));
        var modifiers = new MemberModifiers { IsStatic = words.Contains("static"), IsAsync = words.Contains("async") };

        _ = Bind("void Keep(Value a) with frozen(a)", Host(host), modifiers, input);

        Assert.Equal(expected ? "retain:a:Frozen" : "capture:a", Assert.Single(steps.Events));
    }

    [Fact]
    public void AConstructorCapturesAndAnotherDeclarationDoesNot()
    {
        var constructor = ParsedSyntax.Parse("Box(Value a) with frozen(a) { }", MistParser.WithPositions.ParseConstructorDeclaration);
        var borrowed = new ParameterModifier(false, false, OwnershipKind.Borrowed);

        foreach(var node in new SyntaxNode[] { constructor, constructor.Body })
        {
            _ = ReceiverClauses.Bind(node, constructor.WithClauses, default, [Input(borrowed)], box, steps, TypeReading.Instance);
        }

        Assert.Equal(["retain:a:Frozen", "capture:a"], steps.Events);
    }

    [Theory]
    [InlineData("with readonly ref(a) with frozen(a)", "retain:a:ReadonlyRef capture:a")]
    [InlineData("with frozen(a) with readonly ref(a)", "retain:a:Frozen capture:a")]
    [InlineData("with owned with Value x with ref with Value y with keep(a)", "context:x owned:Box tier context:y capture:a")]
    public void ClausesAreReadInOrderAndASecondCaptureIsRefused(string clauses, string events)
    {
        _ = Bind($"void Keep(Value a) {clauses}", box, Input(new ParameterModifier(false, false, OwnershipKind.Borrowed)));

        Assert.Equal(events, string.Join(" ", steps.Events));
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("with Value x", null)]
    [InlineData("with owned", ThisTier.Owned)]
    [InlineData("with borrowed", ThisTier.Borrowed)]
    [InlineData("with frozen", ThisTier.Frozen)]
    [InlineData("with readonly ref", ThisTier.ReadonlyRef)]
    [InlineData("with owned with borrowed", ThisTier.Borrowed)]
    [InlineData("with owned with ref", null)]
    [InlineData("with ref with frozen", ThisTier.Frozen)]
    public void TheLastTierClauseDecidesEvenWhereItNamesNone(string clauses, ThisTier? expected)
    {
        Assert.Equal(expected, Bind($"void Keep(Value a) {clauses}", box));
    }

    [Theory]
    [InlineData("owned", OwnedRemedy)]
    [InlineData("class", UnownedRemedy)]
    [InlineData("abstract", UnownedRemedy)]
    [InlineData("extension of owned", OwnedRemedy)]
    [InlineData("extension of class", UnownedRemedy)]
    [InlineData("extension of constructed owned", OwnedRemedy)]
    [InlineData("extension of constructed class", UnownedRemedy)]
    [InlineData("extension", UnownedRemedy)]
    public void TheTierRemedyFollowsTheReceiversDefinition(string host, string remedy)
    {
        _ = Bind("void Keep(Value a) with ref", Host(host));

        Assert.Equal(remedy, steps.Remedy);
    }

    [Theory]
    [InlineData(OwnershipKind.Owned)]
    [InlineData(OwnershipKind.Borrowed)]
    [InlineData(OwnershipKind.Unrestricted)]
    public void AProjectedCaptureRetainsWhatTheSlotProjects(OwnershipKind mode)
    {
        var input = Slotted("T a", projected: mode);

        _ = Bind("void Keep(T a) with @discipline(a)", box, input);

        Assert.Equal($"retain:a:{mode}", Assert.Single(steps.Events));
    }

    [Theory]
    [InlineData("own slot", "T a", "with @discipline(a)", "projection")]
    [InlineData("other class", "T a", "with @discipline(a)", "projection")]
    [InlineData("unprojected", "T a", "with @discipline(a)", "projection")]
    [InlineData("plain type", "T a", "with @discipline(a)", "projection")]
    [InlineData("struct", "T a", "with @discipline(a)", "projection")]
    [InlineData("static", "T a", "with @discipline(a)", "projection")]
    [InlineData("async", "T a", "with @discipline(a)", "projection")]
    [InlineData("no syntax", "T a", "with @discipline(a)", "projection")]
    [InlineData("", "owned T a", "with @discipline(a)", "projection")]
    [InlineData("", "ref T a", "with @discipline(a)", "projection")]
    [InlineData("", "readonly T a", "with @discipline(a)", "projection")]
    [InlineData("", "params T a", "with @discipline(a)", "projection")]
    [InlineData("", "T b", "with @discipline(a)", "projection")]
    [InlineData("", "T a", "with @discipline(a) with @discipline(a)", "projection projection")]
    [InlineData("", "T a", "with @discipline(a) with @discipline(b)", "retain:a:Owned projection")]
    [InlineData("", "T a", "with frozen(a) with @discipline(a)", "capture:a retain:a:Owned")]
    [InlineData("retained", "T a", "with @discipline(a)", "projection")]
    public void AProjectedCaptureNeedsOneBareParameterOfTheClassesProjectedSlot(string flaw, string parameter, string clauses, string events)
    {
        var projected = flaw == "unprojected" ? (OwnershipKind?)null : OwnershipKind.Owned;
        ConcreteType host = flaw == "struct" ? HandBuiltModel.Struct("Box") : box;
        var declaring = flaw switch { "own slot" => null, "other class" => HandBuiltModel.Class("Other"), _ => host };
        var input = Slotted(parameter, projected, declaring, flaw != "no syntax", flaw == "plain type" ? HandBuiltModel.Class("Value") : null);
        input.RetainedOwnership = flaw == "retained" ? OwnershipKind.Borrowed : OwnershipKind.Unrestricted;
        var modifiers = new MemberModifiers { IsStatic = flaw == "static", IsAsync = flaw == "async" };

        _ = Bind($"void Keep(T a) {clauses}", host, modifiers, input);

        Assert.Equal(events, string.Join(" ", steps.Events));
    }

    private ThisTier? Bind(string signature, IGenericDeclaration host, params Parameter[] parameters)
    {
        return Bind(signature, host, default, parameters);
    }

    private ThisTier? Bind(string signature, IGenericDeclaration host, MemberModifiers modifiers, params Parameter[] parameters)
    {
        var node = Method(signature);
        return ReceiverClauses.Bind(node, node.WithClauses, modifiers, parameters, host, steps, TypeReading.Instance);
    }

    private static MethodDeclarationNode Method(string signature)
    {
        return ParsedSyntax.Parse($"{signature} {{ }}", MistParser.WithPositions.ParseMethodDeclaration);
    }

    private static WithClauseNode Capture(string kind)
    {
        return kind == "live"
            ? new LiveCaptureClauseWithClauseNode { Parameter = BindingFragments.Token("a") }
            : new ReceiverCaptureClauseWithClauseNode { CaptureKind = BindingFragments.Token(kind), Parameter = BindingFragments.Token("a") };
    }

    private static Parameter Input(ParameterModifier modifier, string name = "a", bool isFlattened = false)
    {
        return new Parameter(name, HandBuiltModel.Class("Value"), modifier) { IsFlattened = isFlattened };
    }

    private Parameter Slotted(
        string written, OwnershipKind? projected = OwnershipKind.Owned, bool hasSyntax = true)
    {
        return Slotted(written, projected, box, hasSyntax, null);
    }

    private static Parameter Slotted(string written, OwnershipKind? projected, MistType? declaring, bool hasSyntax, IMistType? plain)
    {
        var node = ParsedSyntax.Parse($"void Keep({written}) {{ }}", MistParser.WithPositions.ParseMethodDeclaration).Parameters!.Parameter;
        var slot = new TypeParameter("T", 0, new Scope(null), declaring) { ProjectedOwnership = projected };
        return new Parameter(node.Name.Lexeme, plain ?? slot)
        {
            DeclarationNode = hasSyntax ? node : null,
            IsFlattened = node.ParamsModifier is not null,
        };
    }

    private IGenericDeclaration Host(string kind)
    {
        return kind switch
        {
            "class" => box,
            "owned" => HandBuiltModel.OwnedClass("Box"),
            "struct" => HandBuiltModel.Struct("Box"),
            "abstract" => new AbstractType("Shape", "Probe", new Scope(null), null, null),
            _ => new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = Receiver(kind) },
        };
    }

    private IMistType? Receiver(string kind)
    {
        if(kind == "extension")
        {
            return null;
        }

        var definition = kind.EndsWith("owned", StringComparison.Ordinal) ? HandBuiltModel.OwnedClass("Box") : box;
        return kind.Contains("constructed", StringComparison.Ordinal) ? new ConstructedType(definition, [HandBuiltModel.Class("Value")]) : definition;
    }

    private sealed class Steps : IReceiverClauseSteps
    {
        public List<string> Events { get; } = [];

        public string? Remedy { get; private set; }

        public ParameterNode? DeclarationOf(IParameter parameter)
        {
            return ((Parameter)parameter).DeclarationNode;
        }

        public bool IsFlattened(IParameter parameter)
        {
            return ((Parameter)parameter).IsFlattened;
        }

        public bool IsOwned(IConcreteType definition)
        {
            Events.Add($"owned:{definition.Name}");
            return OwnedDeclarations.IsOwned(definition);
        }

        public void Retain(IParameter parameter, OwnershipKind mode)
        {
            Events.Add($"retain:{parameter.Name}:{mode}");
            ((Parameter)parameter).RetainedOwnership = mode;
        }

        public void BindContext(ContextWithClauseWithClauseNode clause)
        {
            Events.Add($"context:{clause.Name.Lexeme}");
        }

        public void RefuseProjection(WithClauseNode clause)
        {
            Events.Add("projection");
        }

        public void RefuseCapture(WithClauseNode clause, string name)
        {
            Events.Add($"capture:{name}");
        }

        public void RefuseTier(WithClauseNode clause, string remedy)
        {
            Events.Add("tier");
            Remedy = remedy;
        }

        public void Unrecognized(WithClauseNode clause)
        {
            throw new InvalidOperationException(clause.GetType().Name);
        }
    }
}