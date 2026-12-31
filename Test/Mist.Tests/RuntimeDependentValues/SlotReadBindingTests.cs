using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "2")]
public sealed class SlotReadFragmentBindingTests
{
    private readonly RuntimeSlotFragments fixture = new();
    private readonly ClassType ring;

    public SlotReadFragmentBindingTests()
    {
        ring = fixture.Ring();
    }

    [Fact]
    public void TheSlotOfAnAbstractIsReadThroughUnknownAndTwoClosingsOfOneAbstractBuild()
    {
        var sized = Sized();
        var one = One(sized);
        var both = fixture.Class("Both");
        both.BaseAbstractTypes.AddRange([Assert.Single(one.BaseAbstractTypes), fixture.Close(sized, fixture.Literal(2))]);

        _ = fixture.Binding.BindStatements("var both = new Both(); ISized<1> one = both; var n = one.N;");
        Assert.Empty(fixture.Binding.Errors());

        _ = fixture.Binding.BindStatements("ISized<unknown> some = new One(); var n = some.N;");
        Assert.Empty(fixture.Binding.Errors());
    }

    [Theory]
    [InlineData("new Ring<4>()", "Capacity", "Capacity")]
    [InlineData("new One()", "N", "N")]
    [InlineData("Api.Narrow()", "N", "M")]
    public void APropertyPatternBindsTheSlotADirectReadBinds(string value, string name, string slot)
    {
        var sized = Sized();
        _ = One(sized);
        var narrow = new AbstractType("INarrow<>", "Probe", fixture.Binding.Types, null, null);
        var m = fixture.Slot(narrow, "M");
        narrow.BaseAbstractTypes.Add(fixture.Close(sized, m));
        fixture.Binding.Register(narrow);
        var api = fixture.Class("Api");
        _ = RuntimeSlotFragments.Method(api, "Narrow", true, fixture.Close(narrow, UnknownType.Instance));

        var statements = fixture.Binding.BindStatements($"var held = {value}; var read = held.{name}; var hit = held is {{ {name}: 1 }};")
            .Statements.OfType<LocalDeclarationStatement>().ToList();
        var read = Assert.IsType<TypeResult>(Assert.IsType<MemberAccessExpression>(statements[1].Initializer).Member);
        var pattern = Assert.IsType<PropertyPattern>(Assert.IsType<IsPatternExpression>(statements[2].Initializer).Pattern);
        var subpattern = Assert.Single(pattern.Subpatterns);

        Assert.False(pattern.IsFailed);
        Assert.Equal(WellKnownTypes.Int32.FullyQualifiedName, subpattern.MemberType.FullyQualifiedName);
        Assert.Equal(slot, Assert.IsType<TypeParameter>(read.Type).Name);
        Assert.Same(read.Type, Assert.IsType<TypeResult>(subpattern.Member).Type);
    }

    [Fact]
    public void AnInstanceReadBindsAsASlotReadAndTheReadThroughTheTypeIsUnchanged()
    {
        _ = fixture.Binding.Local("ring", fixture.Close(ring, fixture.Literal(4)));
        var instance = Assert.IsType<MemberAccessExpression>(fixture.Binding.BindPostfix("ring.Capacity"));
        var through = Assert.IsType<MemberAccessExpression>(fixture.Binding.BindPostfix("Ring<4>.Capacity"));

        Assert.Equal("Capacity", Assert.IsType<TypeParameter>(Assert.IsType<TypeResult>(instance.Member).Type).Name);
        Assert.Equal(WellKnownTypes.Int32.FullyQualifiedName, instance.Type.FullyQualifiedName);
        Assert.Equal(4L, Assert.IsType<LiftedType>(Assert.IsType<ConstructedType>(instance.Receiver.Type).TypeArguments[0]).Value);
        Assert.Equal(WellKnownTypes.Int32.FullyQualifiedName, Assert.IsType<PropertyResult>(through.Member).Property.Type.FullyQualifiedName);
        Assert.Equal("Capacity", Assert.IsType<PropertyResult>(through.Member).Property.ProjectedParameter?.Name);
    }

    [Fact]
    public void ADiagnosticSpellsASlotReadByTheSlotsDomain()
    {
        var n = Assert.IsType<LocalReferenceExpression>(fixture.Binding.Local("n", fixture.Int));
        var capture = new SlotCapture("n", fixture.Int, fixture.Int, n, 0);
        _ = fixture.Binding.Local("ring", fixture.Close(ring, capture.Value));
        _ = fixture.Binding.Local("four", fixture.Close(ring, fixture.Literal(4)));
        _ = fixture.Binding.BindStatements("""
            var a = ring.Capacity();
            var b = four.Capacity[0];
            var (p, q) = ring.Capacity;
            var e = four.Capacity.Nope;
            var f = (ring.Capacity, 1).Nope;
            """);
        var members = fixture.Binding.Errors("MIST0301").Select(diagnostic => diagnostic.Message).ToList();

        Assert.Contains("its type 'int' is not a function type", Assert.Single(fixture.Binding.Errors("MIST0363")).Message, StringComparison.Ordinal);
        Assert.StartsWith("'int' cannot be indexed", Assert.Single(fixture.Binding.Errors("MIST0354")).Message, StringComparison.Ordinal);
        Assert.StartsWith("'int' is not a tuple", Assert.Single(fixture.Binding.Errors("MIST0366")).Message, StringComparison.Ordinal);
        Assert.Equal(2, members.Count);
        Assert.Contains(members, message => message.StartsWith("'int' has no member named 'Nope'", StringComparison.Ordinal));
        Assert.Contains(members, message => message.StartsWith("'(int, int)' has no member named 'Nope'", StringComparison.Ordinal));
    }

    [Fact]
    public void AStatedArgumentIsACaptureOnTheCallAndTheResultTypeSharesIt()
    {
        var api = fixture.Class("Api");
        var slot = new TypeParameter("N", 0, api.Scope, api) { IsDependent = true, Domain = fixture.Int };
        var zeroes = RuntimeSlotFragments.Method(api, "Zeroes", true, fixture.Close(ring, slot));
        slot.DeclaringMethod = zeroes;
        zeroes.TypeParametersList.Add(slot);
        _ = fixture.Binding.Local("count", fixture.Int);
        var declaration = Assert.IsType<LocalDeclarationStatement>(fixture.Binding.BindStatement("var z = Api.Zeroes<count>();"));
        var call = Assert.IsType<InvocationExpression>(declaration.Initializer);
        var capture = Assert.Single(call.Captures);

        Assert.Equal("count", Assert.IsType<LocalReferenceExpression>(capture.Initializer).Local.Name);
        Assert.Same(capture.Value, Assert.IsType<ConstructedType>(declaration.Local.Type).TypeArguments[0]);
        Assert.Same(capture.Value, Assert.IsType<MemberAccessExpression>(call.Receiver).TypeArguments[0]);
    }

    [Fact]
    public void AnInferredParameterOverAClassClosedWithUnknownReadsTheSlotThroughItsDomain()
    {
        var api = fixture.Class("Api");
        var size = RuntimeSlotFragments.Method(api, "Size", true, fixture.Int);
        var slot = fixture.MethodSlot(size);
        size.ParametersList.Add(new Parameter("r", fixture.Close(ring, slot)));
        _ = fixture.Binding.Local("r", fixture.Close(ring, UnknownType.Instance));

        var call = Assert.IsType<InvocationExpression>(fixture.Binding.BindPostfix("Api.Size(r)"));
        var capture = Assert.Single(call.Captures);
        var read = Assert.IsType<MemberAccessExpression>(capture.Initializer);

        Assert.Empty(fixture.Binding.Errors());
        Assert.Equal("r.Capacity", capture.Name);
        Assert.Equal("r", Assert.IsType<LocalReferenceExpression>(read.Receiver).Local.Name);
        Assert.Equal(WellKnownTypes.Int32.FullyQualifiedName, read.Type.FullyQualifiedName);
        Assert.Same(capture.Value, Assert.IsType<ConstructedType>(call.ParameterTypes![0]).TypeArguments[0]);
    }

    [Fact]
    public void ASignatureTypeNamingARegularParameterIsRefused()
    {
        var bad = fixture.Class("Bad");
        fixture.ResolveMethod(bad, "public static Ring<n> Make(int n) { return new Ring<4>(); }");

        Assert.Contains("cannot name the value 'n'", Assert.Single(fixture.Binding.Errors("MIST0487")).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ACastAnAsAndAReadThroughAClosingOwnTheirCaptures()
    {
        _ = fixture.Binding.Local("n", fixture.Int);
        _ = fixture.Binding.Local("four", fixture.Close(ring, fixture.Literal(4)));
        _ = fixture.Binding.Local("thing", UnknownType.Instance);
        var statements = fixture.Binding.BindStatements("""
            var cast = (Ring<n>)four;
            var tested = thing as Ring<n>;
            var read = Ring<n>.Capacity;
            """).Statements.Cast<LocalDeclarationStatement>().ToList();
        var cast = Assert.IsType<CastExpression>(statements[0].Initializer);
        var tested = Assert.IsType<AsExpression>(statements[1].Initializer);
        var read = Assert.IsType<MemberAccessExpression>(statements[2].Initializer);

        Assert.Same(Assert.Single(cast.Captures).Value, Assert.IsType<ConstructedType>(cast.TargetType).TypeArguments[0]);
        Assert.Same(Assert.Single(tested.Captures).Value, Assert.IsType<ConstructedType>(tested.TargetType).TypeArguments[0]);
        Assert.Same(Assert.Single(read.Captures).Value, Assert.IsType<ConstructedType>(Assert.IsType<TypeReferenceExpression>(read.Receiver).ReferencedType).TypeArguments[0]);
        _ = Assert.IsType<PropertyResult>(read.Member);
    }

    [Fact]
    public void AReadOfASlotDeclaredWithAWhereIsTypedByTheDomainAlone()
    {
        var bounded = fixture.Class("Bounded<>");
        fixture.Constrain(fixture.Slot(bounded, "Capacity"), ComparisonKind.GreaterThanOrEqual, 1);
        _ = fixture.Binding.Local("b", fixture.Close(bounded, fixture.Literal(4)));
        var statements = fixture.Binding.BindStatements("var c = b.Capacity; c = 0;").Statements
            .OfType<LocalDeclarationStatement>().ToList();
        var read = Assert.IsType<MemberAccessExpression>(statements[0].Initializer);

        Assert.Equal("Capacity", Assert.IsType<TypeParameter>(Assert.IsType<TypeResult>(read.Member).Type).Name);
        Assert.IsNotType<RefinedType>(read.Type);
        Assert.IsNotType<RefinedType>(statements[0].Local.Type);
        Assert.Equal(WellKnownTypes.Int32.FullyQualifiedName, statements[0].Local.Type.FullyQualifiedName);
    }

    private AbstractType Sized()
    {
        var sized = new AbstractType("ISized<>", "Probe", fixture.Binding.Types, null, null);
        _ = fixture.Slot(sized, "N");
        fixture.Binding.Register(sized);
        return sized;
    }

    private ClassType One(AbstractType sized)
    {
        var one = fixture.Class("One");
        one.BaseAbstractTypes.Add(fixture.Close(sized, fixture.Literal(1)));
        return one;
    }
}