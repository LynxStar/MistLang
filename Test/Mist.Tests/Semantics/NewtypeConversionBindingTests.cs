using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Scaffolding;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Semantics;

public sealed class NewtypeConversionBindingTests
{
    private readonly NewtypeConversionFragments f = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Point", "Position", "Point", "Probe.Position")]
    [InlineData("Money", "Cash", "Money", "Probe.Cash")]
    [InlineData("Position", "Coord", "Point", "Probe.Coord")]
    [InlineData("Reading", "Position", "Point", "Probe.Position")]
    [InlineData("Pair<int,string>", "IntPair", "Pair<int,string>", "Probe.IntPair")]
    [InlineData("Held<int>", "Kept<int>", "Held<int>", "Probe.Kept<Int32>")]
    [InlineData("Held<string>", "Kept<string>", "Held<string>", "Probe.Kept<String>")]
    [InlineData("Pair<string,int>", "Swapped<int,string>", "Pair<string,int>", "Probe.Swapped<Int32, String>")]
    [InlineData("Held<string>", "Kept<int>", "Held<int>", "Probe.Kept<Int32>")]
    public void ACopyCastSelectsTheOperatorAndClosesItsSignature(string from, string to, string parameter, string resultName)
    {
        var selected = Assert.Single(CastOperatorSelection.Best(f[from], f[to], f.Interner));

        Assert.True(selected.Operator is { CopiesClone: true, IsImplicit: false });
        Assert.True(ConversionRelation.IsIdentity(f[parameter], selected.Parameter));
        Assert.True(ConversionRelation.IsIdentity(f[to], selected.Result));
        Assert.Equal(resultName, selected.Result.FullyQualifiedName);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Point leavesAStructClone = position;", "position", "Position", "Point")]
    [InlineData("Money leavesAReadonlyClassClone = cash;", "cash", "Cash", "Money")]
    [InlineData("unknown widensThroughTheSource = position;", "position", "Position", "unknown")]
    [InlineData("Pair<int, string> leavesAConstructedSource = intPair;", "intPair", "IntPair", "Pair<int,string>")]
    [InlineData("Held<int> leavesAGenericClone = kept;", "kept", "Kept<int>", "Held<int>")]
    [InlineData("Pair<string, int> leavesAPermutedStruct = swapped;", "swapped", "Swapped<int,string>", "Pair<string,int>")]
    [InlineData("Wrapper leavesAGenericCloneFreeBeforeADeclaredImplicit = kept;", "kept", "Kept<int>", "Wrapper")]
    [InlineData("(Held<int>, int) leavesAGenericCloneElementwise = keptInATuple;", "keptInATuple", "(Kept<int>,int)", "(Held<int>,int)")]
    [InlineData("Position entersWithoutACast = point;", "point", "Point", "Position")]
    [InlineData("Coord crossesWithoutACast = position;", "position", "Position", "Coord")]
    [InlineData("Entity leavesAMutableClassOnlyByCast = actor;", "actor", "Actor", "Entity")]
    [InlineData("Pair<string, int> leavesOnlyForItsOwnArguments = intPair;", "intPair", "IntPair", "Pair<string,int>")]
    [InlineData("Held<string> leavesOnlyForItsOwnInstance = kept;", "kept", "Kept<int>", "Held<string>")]
    [InlineData("Pair<int, string> leavesOnlyAsItsSourcePermutes = swapped;", "swapped", "Swapped<int,string>", "Pair<int,string>")]
    [InlineData("Held<int> | Entity aUnionLeavesOnlyAsItsConstituentsAre = keptOrEntity;", "keptOrEntity", "Kept<int>|Entity", "Held<int>|Entity")]
    [InlineData("Point | Entity intoACarrier = position;", "position", "Position", "Point|Entity")]
    [InlineData("Held<int> | Entity anInstanceIntoACarrier = kept;", "kept", "Kept<int>", "Held<int>|Entity")]
    [InlineData("Point? intoAnOptional = position;", "position", "Position", "Point?")]
    [InlineData("Held<int>? anInstanceIntoAnOptional = kept;", "kept", "Kept<int>", "Held<int>?")]
    public void CopyAssignmentBindingKeepsTheWrittenSourceAndDestination(string text, string name, string from, string to)
    {
        var binding = new BindingFragments();
        foreach(var key in new[] { "Point", "Money", "Position", "Coord", "Entity", "Wrapper", "Pair<int,string>", "Held<int>" })
        {
            binding.Register(f[key] is ConstructedType closing ? closing.Definition : f[key]);
        }

        var input = Assert.IsType<LocalReferenceExpression>(binding.Local(name, f[from]));
        var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement(text), binding.Binding, binding.Builder));

        Assert.Empty(binding.Diagnostics.ToImmutableArray());
        Assert.True(ReferenceEquals(f[to], declaration.Local.Type) || ConversionRelation.IsIdentity(f[to], declaration.Local.Type));
        var source = declaration.Initializer;
        if((from, to) is ("Position", "Point|Entity") or ("Kept<int>", "Held<int>|Entity"))
        {
            var copy = Assert.IsType<ImplicitConversionExpression>(source);
            var target = to == "Point|Entity" ? f["Point"] : f["Held<int>"];
            Assert.True(copy.Operator?.CopiesClone);
            Assert.True(ConversionRelation.IsIdentity(f[from], copy.ParameterType!));
            Assert.True(ConversionRelation.IsIdentity(target, copy.Type));
            source = copy.Operand;
        }
        else if(to == "Wrapper")
        {
            var conversion = Assert.IsType<ImplicitConversionExpression>(source);
            Assert.Same(Assert.Single(Definition(f[to]).CastOperatorsList), conversion.Operator);
            Assert.True(ConversionRelation.IsIdentity(f["Held<int>"], conversion.ParameterType!));
            Assert.Same(f[to], conversion.Type);
            source = conversion.Operand;
        }

        Assert.Same(input.Local, Assert.IsType<LocalReferenceExpression>(source).Local);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Position entersByCast = (Position)point;", "point", "Point", "Position", "Point")]
    [InlineData("Cash entersAReadonlyClassByCast = (Cash)money;", "money", "Money", "Cash", "Money")]
    [InlineData("Coord crossesThroughTheSource = (Coord)position;", "position", "Position", "Coord", "Point")]
    [InlineData("Position entersThroughADeclaredImplicit = (Position)reading;", "reading", "Reading", "Position", "Point")]
    [InlineData("IntPair entersAConstructedSourceByCast = (IntPair)pair;", "pair", "Pair<int,string>", "IntPair", "Pair<int,string>")]
    [InlineData("var entered = (Position)point;", "point", "Point", "Position", "Point")]
    public void AParsedCopyCastRecordsTheActualOperandAndClosedOperator(
        string text, string name, string from, string to, string parameter)
    {
        var binding = new BindingFragments();
        binding.Register(f[to]);
        var input = Assert.IsType<LocalReferenceExpression>(binding.Local(name, f[from]));

        var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement(text), binding.Binding, binding.Builder));
        var cast = Assert.IsType<CastExpression>(declaration.Initializer);

        Assert.Empty(binding.Diagnostics.ToImmutableArray());
        var operand = cast.Operand;
        if(from == "Reading")
        {
            var conversion = Assert.IsType<ImplicitConversionExpression>(operand);
            var reading = Assert.IsType<ClassType>(f[from]);
            Assert.Same(Assert.Single(reading.CastOperatorsList), conversion.Operator);
            Assert.Same(reading, conversion.ParameterType);
            Assert.Same(f[parameter], conversion.Type);
            operand = conversion.Operand;
        }

        Assert.Same(input.Local, Assert.IsType<LocalReferenceExpression>(operand).Local);
        Assert.Same(f[to], cast.Type);
        Assert.Same(f[to], declaration.Local.Type);
        Assert.NotNull(cast.ParameterType);
        Assert.True(ConversionRelation.IsIdentity(f[parameter], cast.ParameterType));
        var definition = Assert.IsAssignableFrom<ConcreteType>(f[to]);
        Assert.Same(Assert.Single(definition.CastOperatorsList, op => op.CopiesClone && !op.IsImplicit), cast.Operator);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Point leavesFreeAfterADeclaredImplicit = new Gauge();", "Gauge", "Point", null, "conversion")]
    [InlineData("Kept<int> entersAGenericCloneByCast = (Kept<int>)new Held<int>(4);", "Held<int>", "Kept<int>", "Held<int>", "copy")]
    [InlineData("Kept<string> entersAtAnotherInstance = (Kept<string>)new Held<string>(\"s\");", "Held<string>", "Kept<string>", "Held<string>", "copy")]
    [InlineData("Swapped<int, string> entersAPermutedStructByCast = (Swapped<int, string>)new Pair<string, int>(\"d\", 4);", "Pair<string,int>", "Swapped<int,string>", "Pair<string,int>", "copy")]
    [InlineData("var entered = (Swapped<int, string>)new Pair<string, int>(\"d\", 4);", "Pair<string,int>", "Swapped<int,string>", "Pair<string,int>", "copy")]
    [InlineData("Kept<int> entersAGenericCloneWithoutACast = new Held<int>(4);", "Held<int>", "Kept<int>", null, "plain")]
    [InlineData("Kept<int> entersFromAnotherInstance = (Kept<int>)new Held<string>(\"s\");", "Held<string>", "Kept<int>", "Held<int>", "copy")]
    [InlineData("Crated<Entity> entersAnInstanceThatCannotBeCopied = (Crated<Entity>)new Crate<Entity>(entity);", "Crate<Entity>", "Crated<Entity>", "Crate<Entity>", "copy")]
    [InlineData("Crate<Entity> leavesAnInstanceThatCannotBeCopied = (Crate<Entity>)new Crated<Entity>(entity);", "Crated<Entity>", "Crate<Entity>", "Crated<Entity>", "copy")]
    [InlineData("Chain<int> aSelfTypedSlotCopiesNothing = (Chain<int>)new Node<int>(1);", "Node<int>", "Chain<int>", null, "uncopyable")]
    [InlineData("Chain<int> intoTheNewtype = (Chain<int>)new Node<int>(1);", "Node<int>", "Chain<int>", null, "uncopyable")]
    [InlineData("IntChain aSelfTypedSlotCopiesNothingWhenClosed = (IntChain)new Node<int>(1);", "Node<int>", "IntChain", null, "uncopyable")]
    [InlineData("IntChain intoAClosedNewtype = (IntChain)new Node<int>(1);", "Node<int>", "IntChain", null, "uncopyable")]
    [InlineData("Node<int> aSelfTypedSlotLeavesNothingEither = new Chain<int>(1);", "Chain<int>", "Node<int>", null, "plain")]
    [InlineData("Node<int> outOfTheNewtype = new Chain<int>(1);", "Chain<int>", "Node<int>", null, "plain")]
    [InlineData("Packed<int, string> aPackConvertsNothing = (Packed<int, string>)new Tagged<int, string>(1);", "Tagged<int,string>", "Packed<int,string>", null, "uncopyable")]
    public void AConstructorOperandKeepsItsTypeThroughCopyBinding(string text, string from, string to, string? parameter, string form)
    {
        var binding = new BindingFragments();
        var source = Definition(f[from]);
        var target = Definition(f[to]);
        var arguments = from switch
        {
            "Gauge" => [],
            "Tagged<int,string>" => source.TypeParametersList.Take(1).ToList(),
            _ => source.TypeParametersList,
        };
        var constructor = new Constructor(source.Name, source,
            arguments.Select((type, index) => new Parameter($"arg{index}", type)).ToList(), DeclarationFragments.Public)
        {
            DeclaringType = source,
        };
        source.ConstructorsList.Add(constructor);
        binding.Register(source);
        binding.Register(target);
        binding.Register(f.Entity);
        _ = binding.Local("entity", f.Entity);

        var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement(text), binding.Binding, binding.Builder));

        Assert.Empty(binding.Diagnostics.ToImmutableArray());
        Assert.True(ConversionRelation.IsIdentity(f[to], declaration.Local.Type));
        var operand = declaration.Initializer;
        if(form is "copy" or "uncopyable")
        {
            var cast = Assert.IsType<CastExpression>(operand);
            if(parameter is null)
            {
                Assert.Null(cast.Operator);
            }
            else
            {
                Assert.True(cast.Operator?.CopiesClone);
                Assert.True(ConversionRelation.IsIdentity(f[parameter], cast.ParameterType!));
            }

            operand = cast.Operand;
        }
        else if(form == "conversion")
        {
            var conversion = Assert.IsType<ImplicitConversionExpression>(operand);
            Assert.Same(Assert.Single(source.CastOperatorsList), conversion.Operator);
            Assert.Same(source, conversion.ParameterType);
            Assert.Same(f["Position"], conversion.Type);
            operand = conversion.Operand;
        }

        var created = Assert.IsType<NewExpression>(operand);
        Assert.Same(constructor, created.Constructor);
        Assert.True(ConversionRelation.IsIdentity(f[from], created.Type));
        switch(from)
        {
            case "Gauge":
                Assert.Empty(created.Arguments);
                break;
            case "Crate<Entity>" or "Crated<Entity>":
                Assert.Same(binding.Scope.Locals["entity"], Assert.IsType<LocalReferenceExpression>(Assert.Single(created.Arguments)).Local);
                break;
            case "Pair<string,int>":
                Assert.Collection(created.Arguments, first => assertLiteral(first, "d"), second => assertLiteral(second, 4));
                break;
            default:
                var expected = from is "Held<string>" ? (object)"s" : from is "Held<int>" ? 4 : 1;
                assertLiteral(Assert.Single(created.Arguments), expected);
                break;
        }

        void assertLiteral(Expression expression, object expected)
        {
            var literal = Assert.IsType<LiteralExpression>(expression);
            Assert.Equal(expected, literal.Value);
            Assert.Same(binding.Built.Type(expected is string ? "String" : "Int32"), literal.Type);
        }
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Position", "Point|Entity", "Probe.Point")]
    [InlineData("Kept<int>", "Held<int>|Entity", "Probe.Held<Int32>")]
    public void ALeaveIntoAUnion_IsRecordedAsTheCopyItCalls(string from, string to, string result)
    {
        var value = new LocalReferenceExpression(Node(), new LocalVariable("source", f[from]));

        var conversion = Assert.IsType<ImplicitConversionExpression>(ImplicitConversions.At(value, f[to], f.Interner));

        Assert.True(conversion.Operator?.CopiesClone);
        Assert.Equal(result, conversion.Type.FullyQualifiedName);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Position", "Point?")]
    [InlineData("Kept<int>", "Held<int>?")]
    public void ALeaveCSharpCarriesUnaided_StaysContainment(string from, string to)
    {
        var value = new LocalReferenceExpression(Node(), new LocalVariable("source", f[from]));

        Assert.Same(value, ImplicitConversions.At(value, f[to], f.Interner));
        Assert.True(ConversionRelation.IsWithin(f[from], f[to]));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Position", "Point", false)]
    [InlineData("Kept<int>", "Held<int>", false)]
    [InlineData("Point", "Point", true)]
    public void AnExtensionDeclaredForTheSource_ReachesOnlyTheSource(string receiver, string source, bool found)
    {
        var bind = new BindingFragments();
        var block = new ExtensionBlock("self", "", new Scope(null), null) { ResolvedReceiverType = f[source] };
        var method = new Method("Doubled", bind.Built.Type("Int32"), [], DeclarationFragments.Public);
        block.MethodsList.Add(method);
        bind.Built.Model.GetOrAddNamespace("").Extensions[f[source]] = [block];

        var lookup = MemberResolution.Resolve(f[receiver], "Doubled", MemberVisibility.InstanceOnly, Node(), bind.Builder, bind.Scope);

        if(found)
        {
            Assert.Same(method, Assert.Single(Assert.IsType<MethodGroupResult>(lookup.Found).Methods));
            Assert.Empty(bind.Diagnostics.ToImmutableArray());
        }
        else
        {
            _ = Assert.IsType<NotFoundResult>(lookup.Found);
            Assert.True(lookup.Reported);
            Assert.Equal("MIST0301", Assert.Single(bind.Diagnostics.ToImmutableArray()).Number.Value);
        }
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("var onAClosedNewtype = position.Doubled();", "position", "Position", "Point", false)]
    [InlineData("var onAnInstanceOfAGenericNewtype = kept.Doubled();", "kept", "Kept<int>", "Held<int>", false)]
    [InlineData("var onTheSource = point.Doubled();", "point", "Point", "Point", true)]
    public void AParsedExtensionCallRecordsItsLookupOnTheActualReceiver(
        string text, string name, string receiver, string source, bool expected)
    {
        var bind = new BindingFragments();
        var type = f[source];
        bind.Register(Definition(type));
        var member = source == "Point" ? "X" : "Item";
        var extension = ParsedSyntax.Parse(
            $"extension({source} self) {{ public int Doubled() {{ return self.{member} + self.{member}; }} }}",
            MistParser.WithPositions.ParseExtensionBlockDeclaration);
        bind.Builder.PendingExtensions.Add(new PendingExtension(extension, bind.Types, ""));
        new ExtensionBuilder(bind.Builder, bind.Builder.Resolver).BuildAll();
        var block = Assert.Single(bind.Built.Model.Namespaces[""].RegisteredExtensions);
        Assert.True(ConversionRelation.IsIdentity(type, block.ResolvedReceiverType!));
        Assert.Equal("self", block.ReceiverParameterName);
        var method = Assert.Single(block.MethodsList);
        Assert.Equal("Doubled", method.Name);
        Assert.Same(bind.Built.Type("Int32"), method.ReturnType);
        Assert.Empty(method.ParametersList);
        var local = Assert.IsType<LocalReferenceExpression>(bind.Local(name, f[receiver]));

        var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement(text), bind.Binding, bind.Builder));
        var actual = Assert.IsType<InvocationExpression>(declaration.Initializer);
        var memberAccess = Assert.IsType<MemberAccessExpression>(actual.Receiver);
        Assert.Same(local.Local, Assert.IsType<LocalReferenceExpression>(memberAccess.Receiver).Local);

        if(expected)
        {
            Assert.Empty(bind.Diagnostics.ToImmutableArray());
            Assert.Same(method, actual.Method);
        }
        else
        {
            Assert.Null(actual.Method);
            Assert.Equal("MIST0301", Assert.Single(bind.Diagnostics.ToImmutableArray()).Number.Value);
        }
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("position is Point", "position", "Position", "Point")]
    [InlineData("cash is Money", "cash", "Cash", "Money")]
    [InlineData("money is Cash", "money", "Money", "Cash")]
    [InlineData("maybePosition is Point", "maybePosition", "Position?", "Point")]
    [InlineData("kept is Held<int>", "kept", "Kept<int>", "Held<int>")]
    [InlineData("boxedPosition is Position", "boxedPosition", "unknown", "Position")]
    [InlineData("boxedPosition is Point", "boxedPosition", "unknown", "Point")]
    public void AParsedTypeTestKeepsTheCloneAndSourceNominallyDistinct(string text, string name, string from, string to)
    {
        var bind = new BindingFragments();
        bind.Register(Definition(f[to]));
        var value = Assert.IsType<LocalReferenceExpression>(bind.Local(name, f[from]));

        var bound = Assert.IsType<IsPatternExpression>(ExpressionBinder.BindExpression(
            ParsedSyntax.Expression(text), bind.Binding, bind.Builder));

        Assert.Empty(bind.Diagnostics.ToImmutableArray());
        Assert.Same(value.Local, Assert.IsType<LocalReferenceExpression>(bound.Scrutinee).Local);
        var pattern = Assert.IsType<TypeTestPattern>(bound.Pattern);
        Assert.True(ConversionRelation.IsIdentity(f[to], pattern.NarrowedType));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ATestOfAPointFieldUsesTheFieldTypeAndTheWrittenWiderType()
    {
        var bind = new BindingFragments();
        var point = Definition(f["Point"]);
        var field = new Field("X", bind.Built.Type("Int32"), OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = point };
        point.FieldsList.Add(field);
        _ = bind.Local("point", point);

        var bound = Assert.IsType<IsPatternExpression>(ExpressionBinder.BindExpression(
            ParsedSyntax.Expression("point.X is long"), bind.Binding, bind.Builder));

        Assert.Empty(bind.Diagnostics.ToImmutableArray());
        var access = Assert.IsType<MemberAccessExpression>(bound.Scrutinee);
        Assert.Same(field, Assert.IsType<FieldResult>(access.Member).Field);
        Assert.Same(field.Type, access.Type);
        Assert.Same(bind.Built.Type("Int64"), Assert.IsType<TypeTestPattern>(bound.Pattern).NarrowedType);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, 2)]
    [InlineData(true, 0)]
    public void ACloneInsideAGenericOverASourceTheNamespaceCannotName_ConvertsNothing(bool generic, int count)
    {
        var vault = Class("Vault");
        vault.Modifiers = DeclarationFragments.Public;
        var encloser = Class(generic ? "Open<>" : "Plain");
        encloser.BaseType = vault;
        if(generic)
        {
            _ = DeclarationFragments.Parameter(encloser, encloser.Scope, "U");
        }

        var source = new ClassType("Src<>", "Probe", new Scope(null), vault, null)
        {
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Protected, IsReadonly = true },
        };
        _ = DeclarationFragments.Parameter(source, source.Scope, "T");
        var clone = new ClassType("W<>", "Probe", new Scope(null), encloser, null)
        {
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Private },
            CloneSource = source,
        };
        var v = DeclarationFragments.Parameter(clone, clone.Scope, "V");
        clone.CloneSourceType = f.Interner.GetOrCreateConstructedType(source, [v]);

        NewtypeConversions.Synthesize(clone, f.Interner);

        Assert.Equal(count, clone.CastOperatorsList.Count);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void ANestedNewtypeDeclarationResolvesItsProtectedSourceThroughTheEnclosingBase(bool generic)
    {
        var bind = new BindingFragments();
        var vault = new ClassType("Vault", "Probe", bind.Types, null, null) { Modifiers = DeclarationFragments.Public };
        var encloser = new ClassType(generic ? "Open<>" : "Plain", "Probe", bind.Types, null, null)
        {
            Modifiers = DeclarationFragments.Public,
            BaseType = vault,
        };
        if(generic)
        {
            _ = DeclarationFragments.Parameter(encloser, encloser.Scope, "U");
        }

        var parsedSource = ParsedSyntax.Parse("protected readonly class Src<T> { }", MistParser.WithPositions.ParseTypeDeclaration);
        var source = new ClassType("Src<>", "Probe", vault.Scope, vault, parsedSource)
        {
            Modifiers = DeclarationFragments.Public with { Accessibility = Accessibility.Protected, IsReadonly = true },
        };
        _ = DeclarationFragments.Parameter(source, source.Scope, "T");
        vault.NestedTypes.Add(source);
        bind.Register(vault);
        var declaration = ParsedSyntax.Parse("private type W<V> = new Vault.Src<V>;", MistParser.WithPositions.ParseNewtypeDeclaration);
        var clone = new Newtype("W<>", "Probe", encloser.Scope, encloser, declaration);
        var argument = DeclarationFragments.Parameter(clone, clone.Scope, "V");

        new NewtypeBuilder(bind.Builder, bind.Builder.Resolver).Build(clone);

        Assert.Empty(bind.Diagnostics.ToImmutableArray());
        Assert.Equal(Accessibility.Private, clone.Modifiers.Accessibility);
        var closed = Assert.IsType<ConstructedType>(clone.SourceType);
        Assert.Same(source, closed.Definition);
        Assert.Same(argument, Assert.Single(closed.TypeArguments));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AWrittenCloneSourceKeepsItsForwardedPackSpread()
    {
        var binding = new BindingFragments();
        var taggedDeclaration = ParsedSyntax.Parse("public struct Tagged<T, params TRest> { }",
            MistParser.WithPositions.ParseTypeDeclaration);
        var tagged = new StructType("Tagged<,>", "Probe", binding.Types, null, taggedDeclaration);
        var taggedParams = Assert.IsType<BodyTypeTypeDeclarationNode>(taggedDeclaration).TypeBody.TypeParams;
        TypeParameterPopulator.Populate(tagged, tagged.Scope, tagged, taggedParams, binding.Diagnostics);
        var packDomain = Definition(f["Tagged<int,string>"]).TypeParametersList[1].Domain;
        tagged.TypeParametersList[1].Domain = packDomain;
        binding.Register(tagged);
        var declaration = ParsedSyntax.Parse("type Packed<T, params TRest> = new Tagged<T, TRest...>;",
            MistParser.WithPositions.ParseNewtypeDeclaration);
        var clone = new Newtype("Packed<,>", "Probe", binding.Types, null, declaration);
        TypeParameterPopulator.Populate(clone, clone.Scope, clone, declaration.TypeParams, binding.Diagnostics);
        clone.TypeParametersList[1].Domain = packDomain;

        new NewtypeBuilder(binding.Builder, binding.Builder.Resolver).Build(clone);

        Assert.Empty(binding.Diagnostics.ToImmutableArray());
        var source = Assert.IsType<ConstructedType>(clone.SourceType);
        Assert.Same(tagged, source.Definition);
        Assert.Same(clone.TypeParametersList[0], source.TypeArguments[0]);
        var pack = Assert.IsType<TypePackValue>(Assert.IsType<LiftedType>(source.TypeArguments[1]).Value);
        var spread = Assert.IsType<SpreadType>(Assert.Single(pack.Elements));
        Assert.Same(clone.TypeParametersList[1], spread.Operand);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ANewtypeArgument_RanksItsSourceAboveAWiderParameter()
    {
        var sink = Class("Sink");
        var narrow = BindingFragments.Member(sink, "Take", f["int"], f["Point"]);
        var wide = BindingFragments.Member(sink, "Take", f["int"], UnknownType.Instance);
        var argument = new LocalReferenceExpression(Node(), new LocalVariable("position", f["Position"]));

        var selected = OverloadResolution.Select([narrow, wide], [argument], null, null, f.Interner);

        Assert.Same(narrow, selected.Selected);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AParsedCallSelectsTheSourceOverloadForANewtypeArgument()
    {
        var bind = new BindingFragments();
        bind.Register(f["Point"]);
        var sink = bind.BuildClass("Sink", """
            public class Sink
            {
                public static int Take(Point point) { return 1; }
                public static int Take(unknown anything) { return 2; }
            }
            """);
        var narrow = Assert.Single(sink.MethodsList, method => ReferenceEquals(f["Point"], Assert.Single(method.ParametersList).Type));
        _ = Assert.Single(sink.MethodsList, method => ReferenceEquals(UnknownType.Instance, Assert.Single(method.ParametersList).Type));
        Assert.All(sink.MethodsList, method => Assert.True(method.Modifiers.IsStatic));
        var position = Assert.IsType<LocalReferenceExpression>(bind.Local("position", f["Position"]));

        var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement("var chosen = Sink.Take(position);"), bind.Binding, bind.Builder));
        var bound = Assert.IsType<InvocationExpression>(declaration.Initializer);

        Assert.Empty(bind.Diagnostics.ToImmutableArray());
        Assert.Same(narrow, bound.Method);
        Assert.Same(f["Point"], Assert.Single(bound.ParameterTypes!));
        Assert.Same(position.Local, Assert.IsType<LocalReferenceExpression>(Assert.Single(bound.Arguments)).Local);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Position", "Point")]
    [InlineData("Point", "Position")]
    public void AnAsTestCannotUseACopyBetweenTheCloneAndSource(string from, string to)
    {
        Assert.Equal("MIST0403", OperatorBinder.AsFinding(f[from], f[to])?.Number.Value);
    }

    private static ConcreteType Definition(IMistType type)
    {
        return (ConcreteType)(type is ConstructedType closing ? closing.Definition : type);
    }
}