using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ScopeResolverNamedLookupFallbackTests
{
    [Fact]
    public void ObjectNamesTheSameTypeAsTheUnknownKeywordWithoutADeclaration()
    {
        var f = new BindingFragments();

        var spelled = f.Builder.Resolver.ResolveWithFailure(ParsedSyntax.Parse("object", MistParser.WithPositions.ParseTypeReference), f.Types);
        var keyword = f.Builder.Resolver.ResolveWithFailure(
            ParsedSyntax.Parse("unknown", MistParser.WithPositions.ParseTypeReference), f.Types);

        Assert.Same(UnknownType.Instance, keyword.Type);
        Assert.Same(keyword.Type, spelled.Type);
        Assert.False(spelled.IsFailed);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ADeclaredTypeSpelledObjectWithACapitalStaysThatType()
    {
        var f = new BindingFragments();
        var declared = HandBuiltModel.Class("Object");
        f.Register(declared);

        var resolution = f.Builder.Resolver.ResolveWithFailure(ParsedSyntax.Parse("Object", MistParser.WithPositions.ParseTypeReference), f.Types);

        Assert.Same(declared, resolution.Type);
        Assert.False(resolution.IsFailed);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ANestedTypeNameInheritedThroughTwoBasesIsAnAmbiguousTypeReference()
    {
        var f = new BindingFragments();
        var owner = new AbstractType("Combined", "Amb", new Scope(null), null, null);
        foreach(var name in new[] { "First", "Second" })
        {
            var parent = new AbstractType(name, "Amb", new Scope(null), null, null);
            parent.NestedTypes.Add(new ClassType("Part", "Amb", new Scope(null), parent, null) { Modifiers = DeclarationFragments.Public });
            owner.BaseAbstractTypes.Add(parent);
        }

        var node = ParsedSyntax.Parse("Part", MistParser.WithPositions.ParseSingleTypeRef);

        var resolution = f.Builder.Resolver.ResolveNamedTypeWithFailure("Part", owner.Scope, node);

        Assert.Same(ErrorType.Instance, resolution.Type);
        Assert.True(resolution.IsFailed);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0648", diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(1, diagnostic.Position().Start.Column);
        Assert.Equal("The type name 'Part' is ambiguous between inherited types 'Amb.First.Part' and 'Amb.Second.Part'. Use a fully-qualified name to disambiguate.",
            diagnostic.Message);
        Assert.Collection(diagnostic.Arguments,
            name => Assert.Equal("Part", Assert.IsType<NameValue>(name).Name),
            candidates =>
            {
                var types = Assert.IsType<SequenceValue>(candidates);
                Assert.Equal(SlotKind.Type, types.ElementKind);
                Assert.Collection(types.Items,
                    first => Assert.Equal("Amb.First.Part", Assert.IsType<TypeValue>(first).Spelling),
                    second => Assert.Equal("Amb.Second.Part", Assert.IsType<TypeValue>(second).Spelling));
            });
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(true, "Boolean")]
    public void AmbiguousInheritedTypesIdentifyTheirClosedTypes(bool genericPart, string? writtenArgument)
    {
        var f = new BindingFragments();
        var owner = new AbstractType("Combined", "Amb", new Scope(f.Types), null, null);
        var partName = genericPart ? $"Part<{writtenArgument ?? "bool"}>" : "Part";
        var expected = new List<TypeValue>();
        foreach(var (name, argument, spelling) in new[]
        {
            ("First", f.Built.Type("Int32"), "int"),
            ("Second", f.Built.Type("String"), "string"),
        })
        {
            var parent = new AbstractType(name + "<>", "Amb", new Scope(null), null, null);
            parent.TypeParametersList.Add(new TypeParameter("T", 0, parent.Scope, parent));
            var part = new ClassType(genericPart ? "Part<>" : "Part", "Amb", new Scope(null), parent, null) { Modifiers = DeclarationFragments.Public };
            if(genericPart)
            {
                part.TypeParametersList.Add(new TypeParameter("V", 0, part.Scope, part));
            }

            parent.NestedTypes.Add(part);

            var bridge = new AbstractType(name + "Bridge<>", "Amb", new Scope(null), null, null);
            var forwarded = new TypeParameter("U", 0, bridge.Scope, bridge);
            bridge.TypeParametersList.Add(forwarded);
            bridge.BaseAbstractTypes.Add(new ConstructedType(parent, [forwarded]));
            owner.BaseAbstractTypes.Add(new ConstructedType(bridge, [argument]));

            var closed = new ConstructedType(part, genericPart ? [f.Built.Type("Boolean")] : [], new ConstructedType(parent, [argument]));
            expected.Add(DiagnosticSnapshot.Type(closed, $"Amb.{name}<{spelling}>.{partName}"));
        }

        var lacksWrittenArguments = genericPart && writtenArgument is null;
        SingleTypeRefNode node;
        if(lacksWrittenArguments)
        {
            var named = BindingFragments.At<NamedSingleTypeRefSingleTypeRefNode>(12);
            named.Name = BindingFragments.Name("Part");
            named.TypeArgs = BindingFragments.TypeArguments("Boolean");
            node = named;
        }
        else
        {
            node = ParsedSyntax.Parse(partName, MistParser.WithPositions.ParseSingleTypeRef);
        }

        var resolution = f.Builder.Resolver.ResolveWithFailure(node, owner.Scope);

        Assert.Same(ErrorType.Instance, resolution.Type);
        Assert.True(resolution.IsFailed);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0648", diagnostic.Number.Value);
        Assert.Equal(lacksWrittenArguments ? 13 : 1, diagnostic.Position().Start.Column);
        var candidates = Assert.IsType<SequenceValue>(diagnostic.Arguments[1]);
        Assert.Equal(expected, candidates.Items);
        Assert.Equal(partName, Assert.IsType<NameValue>(diagnostic.Arguments[0]).Name);
        Assert.Equal($"The type name '{partName}' is ambiguous between inherited types 'Amb.First<int>.{partName}' and 'Amb.Second<string>.{partName}'. Use a fully-qualified name to disambiguate.",
            diagnostic.Message);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    [InlineData(10)]
    public void AmbiguousInheritedTypeArgumentsOnlyAdmitTheOuterDiagnostic(int depth)
    {
        var f = new BindingFragments();
        var owner = new AbstractType("Combined", "Amb", new Scope(f.Types), null, null);
        foreach(var name in new[] { "First", "Second" })
        {
            var parent = new AbstractType(name, "Amb", new Scope(null), null, null);
            var part = new ClassType("Part<>", "Amb", new Scope(null), parent, null) { Modifiers = DeclarationFragments.Public };
            part.TypeParametersList.Add(new TypeParameter("T", 0, part.Scope, part));
            parent.NestedTypes.Add(part);
            owner.BaseAbstractTypes.Add(parent);
        }

        var text = string.Concat(Enumerable.Repeat("Part<", depth)) + "Boolean" + new string('>', depth);
        var reference = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseTypeReference);

        var resolution = f.Builder.Resolver.ResolveWithFailure(reference, owner.Scope);

        Assert.Same(ErrorType.Instance, resolution.Type);
        Assert.True(resolution.IsFailed);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Same(ProgramModelDiagnostics.AmbiguousInheritedType, diagnostic.Descriptor);
        Assert.Equal(1, diagnostic.Position().Start.Column);
        Assert.Equal(1, f.Diagnostics.Operation.Admitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AmbiguousInheritedTypesInExpressionsIdentifyTheirDependentArguments(bool memberAccess)
    {
        var f = new BindingFragments();
        var owner = new AbstractType("Combined", "Amb", new Scope(f.Types), null, null);
        var integer = f.Built.Type("Int32");
        foreach(var name in new[] { "First", "Second" })
        {
            var parent = new AbstractType(name, "Amb", new Scope(null), null, null);
            var part = new ClassType("Part<>", "Amb", new Scope(null), parent, null) { Modifiers = DeclarationFragments.Public };
            part.TypeParametersList.Add(new TypeParameter("N", 0, part.Scope, part) { IsDependent = true, Domain = integer });
            parent.NestedTypes.Add(part);
            owner.BaseAbstractTypes.Add(parent);
        }

        var scope = new BodyScope(owner.Scope);
        scope.DeclareLocal(new LocalVariable("n", integer), HandBuiltModel.Node(), f.Diagnostics);
        var node = ParsedSyntax.Postfix(memberAccess ? "Part<n>.Read" : "new Part<n>()").Target;

        _ = Assert.IsType<ErrorExpression>(ExpressionBinder.BindPrimary(node, new BindingContext(scope, null), f.Builder));

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Same(ProgramModelDiagnostics.AmbiguousInheritedType, diagnostic.Descriptor);
        Assert.Equal(1, diagnostic.Position().Start.Column);
        var candidates = Assert.IsType<SequenceValue>(diagnostic.Arguments[1]);
        var offset = memberAccess ? 5 : 9;
        Assert.Equal(new TypeValue[]
        {
            new($"<synthetic>:Amb.First.Part<><<synthetic>:n@{offset}>", "Amb.First.Part<n>"),
            new($"<synthetic>:Amb.Second.Part<><<synthetic>:n@{offset}>", "Amb.Second.Part<n>"),
        }, candidates.Items);
    }

    [Fact]
    public void BooleanTypeArgumentsAreLiftedAsTheirOwnBooleanValues()
    {
        var f = new BindingFragments();
        var arguments = ParsedSyntax.Parse("<false, true>", MistParser.WithPositions.ParseTypeArgumentList);

        var lifted = f.Builder.Resolver.ResolveTypeArguments(arguments, f.Types);

        Assert.Equal(2, lifted.Count);
        var no = Assert.IsType<LiftedType>(lifted[0]);
        var yes = Assert.IsType<LiftedType>(lifted[1]);
        Assert.Same(f.Built.Type("Boolean"), no.Type);
        Assert.Equal(false, no.Value);
        Assert.Same(f.Built.Type("Boolean"), yes.Type);
        Assert.Equal(true, yes.Value);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("Probe.Missing<Int32>.Inner", "Missing")]
    [InlineData("Probe.Known.Missing.Outer<Int32>.Inner", "Missing")]
    [InlineData("Unknown.Outer<Int32>.Inner", "Unknown")]
    public void AnUnresolvedOuterDefinitionReportsOnlyTheFirstMissingSegment(string text, string missing)
    {
        var f = new BindingFragments();
        _ = f.Built.Model.GetOrAddNamespace("Probe.Known");
        var reference = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseTypeReference);
        var resolution = f.Builder.Resolver.ResolveWithFailure(reference, f.Types);

        Assert.Same(ErrorType.Instance, resolution.Type);
        Assert.True(resolution.IsFailed);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0298", diagnostic.Number.Value);
        var start = text.IndexOf(missing, StringComparison.Ordinal) + 1;
        Assert.Equal(start, diagnostic.Position().Start.Column);
        Assert.Equal(start + missing.Length, diagnostic.Position().End.Column);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASpreadOverANameThatIsNotAPackIsRefusedAtTheSpread(bool typeParameter)
    {
        var f = new BindingFragments();
        f.Register(typeParameter
            ? new TypeParameter("Operand", 0, f.Types, null) { PackKind = TypePackKind.None }
            : HandBuiltModel.Class("Operand"));
        var spread = ParsedSyntax.Parse("Operand...", MistParser.WithPositions.ParseTypeReference);
        var resolution = f.Builder.Resolver.ResolveWithFailure(spread, f.Types);

        Assert.Same(ErrorType.Instance, resolution.Type);
        Assert.True(resolution.IsFailed);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0645", diagnostic.Number.Value);
        Assert.Equal("'Operand' is not a type pack and cannot be spread.", diagnostic.Message);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(1, diagnostic.Position().Start.Column);
    }

    [Fact]
    public void AnUnresolvedSpreadOperandReportsOnlyItsFailedLookup()
    {
        var f = new BindingFragments();
        var spread = ParsedSyntax.Parse("Missing...", MistParser.WithPositions.ParseSingleTypeRef);

        var resolution = f.Builder.Resolver.ResolveWithFailure(spread, f.Types);

        Assert.Same(ErrorType.Instance, resolution.Type);
        Assert.True(resolution.IsFailed);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0298", diagnostic.Number.Value);
        Assert.Equal(1, diagnostic.Position().Start.Column);
    }

    [Theory]
    [InlineData("Probe", "Operand", "MIST0645", "'Probe.Operand' is not a type pack and cannot be spread.")]
    [InlineData("Operand", "Missing", "MIST0298", "The type 'Operand.Missing' could not be found.")]
    public void AQualifiedSpreadOperandIsResolvedAsAWhole(string first, string last, string code, string message)
    {
        var f = new BindingFragments();
        f.Register(HandBuiltModel.Class("Operand"));
        var spread = ParsedSyntax.Parse($"{first}.{last}...", MistParser.WithPositions.ParseSingleTypeRef);

        var resolution = f.Builder.Resolver.ResolveWithFailure(spread, f.Types);

        Assert.Same(ErrorType.Instance, resolution.Type);
        Assert.True(resolution.IsFailed);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal(code, diagnostic.Number.Value);
        Assert.Equal(message, diagnostic.Message);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(1, diagnostic.Position().Start.Column);
    }
}