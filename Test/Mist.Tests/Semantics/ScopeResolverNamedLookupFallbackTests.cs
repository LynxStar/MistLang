using Mist.Common.Diagnostics;
using Mist.Common.Source;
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

        var spelled = f.Builder.Resolver.ResolveWithFailure(BindingFragments.TypeName("object"), f.Types);
        var keyword = f.Builder.Resolver.ResolveWithFailure(
            new TypeReferenceNode { First = new UnknownSingleTypeRefSingleTypeRefNode() }, f.Types);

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

        var resolution = f.Builder.Resolver.ResolveWithFailure(BindingFragments.TypeName("Object"), f.Types);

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

        var node = BindingFragments.At<NamedSingleTypeRefSingleTypeRefNode>(12);

        var resolution = f.Builder.Resolver.ResolveNamedTypeWithFailure("Part", owner.Scope, node);

        Assert.Same(ErrorType.Instance, resolution.Type);
        Assert.True(resolution.IsFailed);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0648", diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(13, diagnostic.Position().Start.Column);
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

        var node = BindingFragments.At<NamedSingleTypeRefSingleTypeRefNode>(12);
        node.Name = BindingFragments.Name("Part");
        node.TypeArgs = genericPart ? BindingFragments.TypeArguments("Boolean") : null;
        if(writtenArgument is not null && node.TypeArgs is { } arguments)
        {
            var suffix = $"<{writtenArgument}>";
            arguments.Origin = new ParsedOrigin(new SourceText("Test.mist", "Part" + suffix));
            arguments.Span = new(4, suffix.Length);
        }

        var resolution = f.Builder.Resolver.ResolveWithFailure(node, owner.Scope);

        Assert.Same(ErrorType.Instance, resolution.Type);
        Assert.True(resolution.IsFailed);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0648", diagnostic.Number.Value);
        Assert.Equal(13, diagnostic.Position().Start.Column);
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

        var reference = BindingFragments.TypeName("Boolean");
        for(var level = 0; level < depth; level++)
        {
            var part = BindingFragments.At<NamedSingleTypeRefSingleTypeRefNode>(12 + 5 * (depth - level - 1));
            part.Name = BindingFragments.Name("Part");
            part.TypeArgs = new TypeArgumentListNode
            {
                TypeArgument = new TypeReferenceTypeArgumentTypeArgumentNode { Type = reference },
            };
            reference = new TypeReferenceNode { First = part };
        }

        var resolution = f.Builder.Resolver.ResolveWithFailure(reference, owner.Scope);

        Assert.Same(ErrorType.Instance, resolution.Type);
        Assert.True(resolution.IsFailed);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Same(ProgramModelDiagnostics.AmbiguousInheritedType, diagnostic.Descriptor);
        Assert.Equal(13, diagnostic.Position().Start.Column);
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
        var argument = BindingFragments.At<NamedSingleTypeRefSingleTypeRefNode>(21);
        argument.Name = BindingFragments.At<QualifiedIdentifierNode>(21);
        argument.Name.IDENTIFIER = BindingFragments.Token("n");
        var arguments = new TypeArgumentListNode
        {
            TypeArgument = new TypeReferenceTypeArgumentTypeArgumentNode { Type = new TypeReferenceNode { First = argument } },
        };
        var typeName = BindingFragments.Name("Part");
        PrimaryNode node = memberAccess
            ? new GenericTypeMemberAccessExpressionPrimaryNode { Type = typeName, TypeArgs = arguments, Member = BindingFragments.Token("Read") }
            : new ObjectCreationExpressionPrimaryNode { Type = typeName, TypeArgs = arguments };
        node.Origin = HandBuiltModel.Node(12).Origin;
        node.Span = new(12, 1);

        _ = Assert.IsType<ErrorExpression>(ExpressionBinder.BindPrimary(node, new BindingContext(scope, null), f.Builder));

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Same(ProgramModelDiagnostics.AmbiguousInheritedType, diagnostic.Descriptor);
        Assert.Equal(13, diagnostic.Position().Start.Column);
        var candidates = Assert.IsType<SequenceValue>(diagnostic.Arguments[1]);
        Assert.Equal(new TypeValue[]
        {
            new("<synthetic>:Amb.First.Part<><<synthetic>:n@21>", "Amb.First.Part<n>"),
            new("<synthetic>:Amb.Second.Part<><<synthetic>:n@21>", "Amb.Second.Part<n>"),
        }, candidates.Items);
    }

    [Fact]
    public void BooleanTypeArgumentsAreLiftedAsTheirOwnBooleanValues()
    {
        var f = new BindingFragments();
        var arguments = new TypeArgumentListNode
        {
            TypeArgument = new FalseLiteralTypeArgumentTypeArgumentNode(),
            TypeArguments = [new TrueLiteralTypeArgumentTypeArgumentNode()],
        };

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
        var parts = text[..text.IndexOf('<')].Split('.');
        var reference = new NestedGenericSingleTypeRefSingleTypeRefNode
        {
            Origin = new ParsedOrigin(new SourceText("hand-built.mist", text)),
            Span = new Storm.Runtime.SourceSpan(0, text.Length),
            Outer = new QualifiedIdentifierNode
            {
                IDENTIFIER = positioned(parts[0]),
                IDENTIFIERs = [.. parts.Skip(1).Select(positioned)],
            },
            OuterArgs = BindingFragments.TypeArguments("Int32"),
            Nested = BindingFragments.Name("Inner"),
        };

        var resolution = f.Builder.Resolver.ResolveWithFailure(new TypeReferenceNode { First = reference }, f.Types);

        Assert.Same(ErrorType.Instance, resolution.Type);
        Assert.True(resolution.IsFailed);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0298", diagnostic.Number.Value);
        var start = text.IndexOf(missing, StringComparison.Ordinal) + 1;
        Assert.Equal(start, diagnostic.Position().Start.Column);
        Assert.Equal(start + missing.Length, diagnostic.Position().End.Column);

        Storm.Runtime.Token positioned(string name)
        {
            var token = BindingFragments.Token(name);
            var span = new Storm.Runtime.SourceSpan(text.IndexOf(name, StringComparison.Ordinal), name.Length);
            return new Storm.Runtime.Token(token.Kind, span, token.Start, token.End, token.Channel, token.Lexeme);
        }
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
        var spread = BindingFragments.At<SpreadSingleTypeRefSingleTypeRefNode>(16);
        spread.Name = BindingFragments.Name("Operand");

        var resolution = f.Builder.Resolver.ResolveWithFailure(new TypeReferenceNode { First = spread }, f.Types);

        Assert.Same(ErrorType.Instance, resolution.Type);
        Assert.True(resolution.IsFailed);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0645", diagnostic.Number.Value);
        Assert.Equal("'Operand' is not a type pack and cannot be spread.", diagnostic.Message);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(17, diagnostic.Position().Start.Column);
    }

    [Fact]
    public void AnUnresolvedSpreadOperandReportsOnlyItsFailedLookup()
    {
        var f = new BindingFragments();
        var spread = BindingFragments.At<SpreadSingleTypeRefSingleTypeRefNode>(16);
        spread.Name = BindingFragments.Name("Missing");

        var resolution = f.Builder.Resolver.ResolveWithFailure(spread, f.Types);

        Assert.Same(ErrorType.Instance, resolution.Type);
        Assert.True(resolution.IsFailed);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0298", diagnostic.Number.Value);
        Assert.Equal(17, diagnostic.Position().Start.Column);
    }

    [Theory]
    [InlineData("Probe", "Operand", "MIST0645", "'Probe.Operand' is not a type pack and cannot be spread.")]
    [InlineData("Operand", "Missing", "MIST0298", "The type 'Operand.Missing' could not be found.")]
    public void AQualifiedSpreadOperandIsResolvedAsAWhole(string first, string last, string code, string message)
    {
        var f = new BindingFragments();
        f.Register(HandBuiltModel.Class("Operand"));
        var spread = BindingFragments.At<SpreadSingleTypeRefSingleTypeRefNode>(16);
        spread.Name = new QualifiedIdentifierNode
        {
            IDENTIFIER = BindingFragments.Token(first),
            IDENTIFIERs = [BindingFragments.Token(last)],
        };

        var resolution = f.Builder.Resolver.ResolveWithFailure(spread, f.Types);

        Assert.Same(ErrorType.Instance, resolution.Type);
        Assert.True(resolution.IsFailed);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal(code, diagnostic.Number.Value);
        Assert.Equal(message, diagnostic.Message);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(17, diagnostic.Position().Start.Column);
    }
}