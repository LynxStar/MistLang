using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.NewtypeFragments;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Tests.Semantics;

public sealed class NewtypeCloneTests
{
    [Fact]
    [Trait("Tier", "2")]
    public void ANewtypeOverAClass_IsAClassWithItsSourcesBases()
    {
        var f = new BindingFragments();
        var tiger = Tiger(f);
        var jaguar = Assert.IsType<ClassType>(Clone(f, "type Jaguar = new Tiger;"));

        NewtypeConversions.Synthesize(jaguar, f.Built.Interner);

        Assert.Same(tiger, jaguar.CloneSource);
        Assert.False(ConversionRelation.IsWithin(jaguar, tiger));
        Assert.False(ConversionRelation.IsWithin(tiger, jaguar));
        Assert.Empty(jaguar.PackedRegions);
        Assert.Equal("Probe.Cat", jaguar.BaseType?.FullyQualifiedName);
        Assert.Equal("Probe.IStriped", Assert.Single(jaguar.BaseAbstractTypes).FullyQualifiedName);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ANewtypeOverAStruct_IsAStruct()
    {
        var f = new BindingFragments();
        var point = Point(f);
        var position = Assert.IsType<StructType>(Clone(f, "type Position = new Point;"));

        Assert.Same(point, position.CloneSource);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void TheClone_IsWithinItsSourcesBasesAndNeverTheSource()
    {
        var cat = HandBuiltModel.Class("Cat");
        var striped = new AbstractType("IStriped", "Probe", new Scope(null), null, null);
        var tiger = HandBuiltModel.Class("Tiger", cat);
        tiger.BaseAbstractTypes.Add(striped);
        var jaguar = HandBuiltModel.Class("Jaguar", cat);
        jaguar.BaseAbstractTypes.Add(striped);
        jaguar.CloneSource = tiger;
        jaguar.CloneSourceType = tiger;
        jaguar.CastOperatorsList.Add(new CastOperator(tiger, new Parameter("value", jaguar), false, DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = jaguar,
            CopiesClone = true,
            CopiesDerivedClone = true,
        });

        Assert.True(ConversionRelation.IsWithin(jaguar, cat));
        Assert.True(ConversionRelation.IsWithin(jaguar, striped));
        Assert.False(ConversionRelation.IsWithin(jaguar, tiger));
        Assert.False(ConversionRelation.IsWithin(tiger, jaguar));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("var twin = jaguar.Twin();", "Probe.Jaguar")]
    [InlineData("var moved = position.Moved();", "Probe.Position")]
    public void AMemberAnsweringTheSource_AnswersTheClone(string statement, string expected)
    {
        var f = new BindingFragments();
        if(expected == "Probe.Jaguar")
        {
            _ = Tiger(f);
            _ = f.Local("jaguar", Clone(f, "type Jaguar = new Tiger;"));
        }
        else
        {
            _ = Point(f);
            _ = f.Local("position", Clone(f, "type Position = new Point;"));
        }

        Assert.Equal(expected, BindLocal(f, statement).Local.Type.FullyQualifiedName);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheClonesBody_ConstructsTheClone()
    {
        var f = new BindingFragments();
        _ = Tiger(f);
        var jaguar = Assert.IsType<ClassType>(Clone(f, "type Jaguar = new Tiger;"));
        var twin = jaguar.MethodsList.Single(method => method.Name == "Twin");

        var returned = Assert.IsType<ReturnStatement>(Assert.Single(twin.Body!.Statements));
        var creation = Assert.IsType<NewExpression>(returned.Value);
        Assert.Same(jaguar, creation.Type);
        Assert.Same(jaguar, creation.Constructor?.DeclaringType);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ATypeNestedInTheSource_IsNotCloned()
    {
        var f = new BindingFragments();
        var tiger = Tiger(f);
        var jaguar = Assert.IsType<ClassType>(Clone(f, "type Jaguar = new Tiger;"));

        Assert.Empty(jaguar.NestedTypes);
        Assert.Same(Assert.Single(tiger.NestedTypes), jaguar.FieldsList.Single(field => field.Name == "Pattern").Type);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AConformanceDeclaredOutsideTheSource_DoesNotReachTheClone()
    {
        var f = new BindingFragments();
        var tiger = Tiger(f);
        var named = new AbstractType("INamed", "Probe", f.Types, null, null);
        var declaration = ParsedSyntax.Parse("with Tiger : INamed { Title as Label; }", MistParser.WithPositions.ParseWithDeclaration);
        tiger.ConformancesList.Add(new ConformanceDeclaration(tiger, named, "Probe", [], [], declaration));
        var jaguar = Assert.IsType<ClassType>(Clone(f, "type Jaguar = new Tiger;"));

        Assert.NotEmpty(tiger.ConformancesList);
        Assert.Empty(jaguar.ConformancesList);
        Assert.False(ConversionRelation.IsWithin(jaguar, named));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ASourceMemberThatFailsOnlyForTheClone_IsReportedAtTheNewtypeAndTheSourcesOwnMistakeOnce()
    {
        var built = new HandBuiltModel();
        var lion = HandBuiltModel.Class("Lion");
        var puma = HandBuiltModel.Class("Puma");
        puma.CloneSource = lion;
        puma.CloneSourceType = lion;
        puma.NewtypeDeclaration = ParsedSyntax.Parse("type Puma = new Lion;", MistParser.WithPositions.ParseNewtypeDeclaration);
        var source = ParsedSyntax.Parse("""
            public class Lion
            {
                public void Enroll() { Zoo.Admit(this); }
                public void Broken() { int count = "many"; }
            }
            """, MistParser.WithPositions.ParseTypeBodyDeclaration);
        var enroll = Assert.IsType<MethodMemberMemberDeclarationNode>(source.Members[0]).Method;
        var broken = Assert.IsType<MethodMemberMemberDeclarationNode>(source.Members[1]).Method;
        var argument = Assert.Single(descendants(enroll).OfType<ThisExpressionPrimaryNode>());
        var initializer = Assert.Single(descendants(broken).OfType<StringLiteralExpressionPrimaryNode>());
        puma.MethodsList.Add(new Method("Broken", built.Type("Void"), [], DeclarationFragments.Public) { DeclarationNode = broken, DeclaringType = puma });
        puma.MethodsList.Add(new Method("Enroll", built.Type("Void"), [], DeclarationFragments.Public) { DeclarationNode = enroll, DeclaringType = puma });
        var bag = new DiagnosticBag();

        static IEnumerable<SyntaxNode> descendants(SyntaxNode node)
        {
            return node.Children().OfType<SyntaxNode>().SelectMany(child => descendants(child).Prepend(child));
        }

        void mismatch(SyntaxNode expression, IMistType from, IMistType to)
        {
            bag.ReportAtNodeTyped(ProgramAnalysisDiagnostics.NoImplicitConversion, expression, null,
                DiagnosticSnapshot.Type(from), DiagnosticSnapshot.Type(to), new OptionalValue(SlotKind.Text, null));
        }

        mismatch(initializer, built.Type("String"), built.Type("Int32"));
        var original = Assert.Single(bag.Admitted);
        CloneDiagnostics.Run([puma], _ =>
        {
            mismatch(argument, puma, lion);
            mismatch(initializer, built.Type("String"), built.Type("Int32"));
        }, bag);

        var cloneFailure = Assert.Single(bag.Admitted, finding => finding.Number.Value == "MIST0418");
        Assert.Contains("'Puma' cannot clone 'Lion', whose member 'Enroll'", cloneFailure.Message, StringComparison.Ordinal);
        Assert.Equal(DiagnosticHelper.ResolveLocation(puma.NewtypeDeclaration).Location, cloneFailure.Location);
        Assert.Same(original, Assert.Single(bag.Admitted, finding => finding.Number.Value == "MIST0157"));
        Assert.Equal(2, bag.Admitted.Count);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ANewtypeOverAConstruction_IsANonGenericCloneWithItsArgumentsInItsMembers()
    {
        var f = new BindingFragments();
        _ = Box(f);
        var intBox = Assert.IsType<ClassType>(Clone(f, "type IntBox = new Box<int>;"));

        Assert.Empty(intBox.TypeParametersList);
        Assert.Equal("Probe.Box<Int32>", intBox.CloneSourceType?.FullyQualifiedName);
        Assert.Same(f.Built.Type("Int32"), intBox.MethodsList.Single(method => method.Name == "Get").ReturnType);
        var set = intBox.MethodsList.Single(method => method.Name == "Set");
        Assert.Same(f.Built.Type("Int32"), Assert.Single(set.ParametersList).Type);
        Assert.Same(intBox, intBox.MethodsList.Single(method => method.Name == "Again").ReturnType);
        Assert.Equal("Probe.Box<String>", intBox.MethodsList.Single(method => method.Name == "Named").ReturnType.FullyQualifiedName);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Again", "Int32", "Probe.IntBox")]
    [InlineData("Named", "String", "Probe.Box<String>")]
    public void TheSourceNamedInTheClonesBody_IsTheCloneOnlyWithTheClonesArguments(string method, string argument, string expected)
    {
        var built = new HandBuiltModel();
        var box = HandBuiltModel.Class("Box<>");
        _ = DeclarationFragments.Parameter(box, box.Scope, "T");
        var scope = new CloneScope(null, box, new Scope(null)) { Arguments = [built.Type("Int32")] };
        var clone = new ClassType("IntBox", "Probe", scope, null, null);
        scope.Clone = clone;
        var arguments = new[] { built.Type(argument) };

        var renamed = CloneRenaming.Rename(new MethodScope(clone.Scope), box, arguments, built.Interner);

        Assert.Same(method == "Again" ? clone : null, renamed);
        var resolved = renamed ?? built.Interner.GetOrCreateConstructedType(box, arguments);
        Assert.Equal(expected, resolved.FullyQualifiedName);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Boxes<>", "Probe.Boxes<String>")]
    [InlineData("Swap<,>", "Probe.Swap<String, Int32>")]
    public void AGenericNewtype_NamesEachInstanceOfItsSourceAsTheInstanceOfItselfThatClonesIt(string name, string expected)
    {
        var built = new HandBuiltModel();
        var swap = name == "Swap<,>";
        ConcreteType source = swap ? HandBuiltModel.Struct("Pair<,>") : HandBuiltModel.Class("Box<>");
        var scope = new CloneScope(null, source, new Scope(null));
        ConcreteType clone = swap ? new StructType(name, "Probe", scope, null, null) : new ClassType(name, "Probe", scope, null, null);
        scope.Clone = clone;
        var first = DeclarationFragments.Parameter(clone, clone.Scope, swap ? "A" : "U");
        scope.Arguments = swap ? [DeclarationFragments.Parameter(clone, clone.Scope, "B"), first] : [first];
        IMistType[] arguments = swap ? [built.Type("Int32"), built.Type("String")] : [built.Type("String")];

        var renamed = CloneRenaming.Rename(clone.Scope, source, arguments, built.Interner);

        Assert.Equal(expected, renamed?.FullyQualifiedName);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void FlippedOnSwap_ReversesTheClonesOwnTypeParameters()
    {
        var f = new BindingFragments();
        _ = Pair(f);
        var swap = Clone(f, "type Swap<A, B> = new Pair<B, A>;");

        var flipped = swap.MethodsList.Single(method => method.Name == "Flipped");
        var result = Assert.IsType<ConstructedType>(flipped.ReturnType);
        Assert.Same(swap, result.Definition);
        Assert.Collection(result.TypeArguments,
            first => Assert.Same(swap.TypeParametersList[1], first),
            second => Assert.Same(swap.TypeParametersList[0], second));

        var call = BindLocal(f, "var flipped = new Swap<int, string>(\"s\", 1).Flipped();");
        Assert.Equal("Probe.Swap<String, Int32>", call.Local.Type.FullyQualifiedName);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ASourcesConstraint_ConstrainsTheCloneParameterItIsBoundTo()
    {
        var f = new BindingFragments();
        var rank = new AbstractType("IRank", "Probe", f.Types, null, null);
        _ = BindingFragments.Member(rank, "Rank", f.Built.Type("Int32"));
        f.Register(rank);
        var sorted = new ClassType("Sorted<>", "Probe", f.Types, null, ParsedSyntax.Parse("""
            public class Sorted<T> where T : IRank
            {
                public T Low;
                public Sorted(T low) { this.Low = low; }
                public int Floor() { return Low.Rank(); }
            }
            """, MistParser.WithPositions.ParseTypeDeclaration));
        _ = DeclarationFragments.Parameter(sorted, sorted.Scope, "T");
        f.Register(sorted);
        var ranked = Assert.IsType<ClassType>(Clone(f, "type Ranked<V> = new Sorted<V>;"));
        var constraint = Assert.IsType<TypeConstraint>(Assert.Single(Assert.Single(ranked.TypeParametersList).ConstraintsList));

        Assert.Same(rank, constraint.ConstraintType);
    }

    [Trait("Tier", "2")]
    [Theory]
    [InlineData("Probe.Spot", "Probe.Pair<Int32, String>")]
    [InlineData("Probe.BoxAgain", "Probe.IntBox")]
    [InlineData("Probe.Two", "Probe.Bundle<[Int32, String]>")]
    [InlineData("Probe.Holding", "Probe.Outer<String>.Inner")]
    [InlineData("Probe.Parenthesized", "Probe.Point")]
    public void ASourceReachedThroughAnAliasANewtypeAPackAnEnclosingInstanceOrParentheses_IsCloned(string newtype, string source)
    {
        Assert.Equal(source, GenericNamed(new BindingFragments(), newtype).CloneSourceType?.FullyQualifiedName);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Probe.BoxAgain", "Probe.IntBox", "Probe.Box<>")]
    [InlineData("Probe.BoxesAgain<>", "Probe.Boxes<W>", "Probe.Box<>")]
    [InlineData("Probe.SwapBack<,>", "Probe.Swap<Y, X>", "Probe.Pair<,>")]
    public void ACloneOfAClone_NamesItsImmediateSourceAndIsBoundFromTheRootDeclaration(string newtype, string source, string root)
    {
        var clone = GenericNamed(new BindingFragments(), newtype);

        Assert.Equal(source, clone.CloneSourceType?.FullyQualifiedName);
        Assert.Equal(root, clone.CloneSource?.FullyQualifiedName);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Probe.BoxesAgain<>", "var named = new BoxesAgain<string>(\"s\").Named();", "Probe.BoxesAgain<String>")]
    [InlineData("Probe.SwapBack<,>", "var flipped = new SwapBack<int, string>(1, \"s\").Flipped();", "Probe.SwapBack<String, Int32>")]
    [InlineData("Probe.BoxAgain", "var again = new BoxAgain(1).Again();", "Probe.BoxAgain")]
    public void ACloneOfACloneRenamesTheRootDeclarationForItselfThroughEveryArgument(string newtype, string statement, string expected)
    {
        var f = new BindingFragments();
        _ = GenericNamed(f, newtype);
        Assert.Equal(expected, BindLocal(f, statement).Local.Type.FullyQualifiedName);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Probe.SpotAgain", "Probe.Spot")]
    [InlineData("Probe.SwapBack<,>", "Probe.Swap<Y, X>")]
    public void ACloneOfACopyableClone_ConvertsWithItsImmediateSourceOnly(string newtype, string source)
    {
        var f = new BindingFragments();
        var clone = GenericNamed(f, newtype);
        NewtypeConversions.Synthesize(clone, f.Built.Interner);

        Assert.DoesNotContain(clone.FieldsList, field => field.Name == "Value");
        var intoClone = Assert.Single(clone.CastOperatorsList, conversion => conversion.CopiesClone && !conversion.IsImplicit);
        Assert.Empty(CastOperatorSelection.Implicit(intoClone.SourceParameter.Type, intoClone.TargetType, f.Built.Interner));
        Assert.Equal(2, clone.CastOperatorsList.Count(castOperator => castOperator.CopiesClone));
        Assert.All(
            clone.CastOperatorsList.Where(castOperator => castOperator.CopiesClone),
            castOperator => Assert.Contains(source, new[] { castOperator.TargetType.FullyQualifiedName, castOperator.SourceParameter.Type.FullyQualifiedName }));
    }

    [Trait("Tier", "2")]
    [Theory]
    [InlineData("Probe.Two", "Again", "Probe.Two")]
    [InlineData("Probe.Id<>", "Moved", "Probe.Id<T>")]
    public void TheSourceNamedInsideAPackOrAGenericCloneOfAPlainSource_IsTheClone(string newtype, string method, string expected)
    {
        var clone = GenericNamed(new BindingFragments(), newtype);

        Assert.Equal(expected, clone.MethodsList.Single(member => member.Name == method).ReturnType.FullyQualifiedName);
    }

    [Trait("Tier", "2")]
    [Fact]
    public void AnEnclosingInstancesArgument_ReachesTheClonesMembers()
    {
        var holding = Assert.IsType<ClassType>(GenericNamed(new BindingFragments(), "Probe.Holding"));

        Assert.Equal("Standard.String", holding.FieldsList.Single(field => field.Name == "Held").Type.FullyQualifiedName);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AReadonlyNewtype_ClonesItsSourceAsAReadonlyTypeWithTheNewtypesAccessibilityAndTheSourcesOtherModifiers()
    {
        var frozen = Assert.IsType<ClassType>(FrozenNamed("Probe.FrozenGauge"));

        Assert.True(frozen.Modifiers.IsReadonly);
        Assert.True(frozen.Modifiers.IsSealed);
        Assert.Equal(Accessibility.Internal, frozen.Modifiers.Accessibility);
        Assert.True(Assert.Single(frozen.FieldsList).Modifiers.IsReadonly);
        Assert.True(frozen.MethodsList.Single(method => method.Name == "Doubled").Modifiers.IsReadonly);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Probe.FrozenAgain", true)]
    [InlineData("Probe.LooseGauge", false)]
    [InlineData("Probe.Gauge", false)]
    public void ReadonlyReachesTheClonesOfAReadonlyNewtypeAndNeitherItsSourceNorAPlainNewtype(string type, bool expected)
    {
        var built = Assert.IsType<ClassType>(FrozenNamed(type));

        Assert.Equal(expected, built.Modifiers.IsReadonly);
        Assert.Equal(expected, Assert.Single(built.FieldsList).Modifiers.IsReadonly);
    }

    private static ConcreteType GenericNamed(BindingFragments f, string name)
    {
        switch(name)
        {
            case "Probe.Spot":
            case "Probe.SpotAgain":
                var pair = Pair(f);
                var coord = new TypeAlias("Coord", "Probe", f.Types, null,
                    ParsedSyntax.Parse("type Coord = Pair<int, string>;", MistParser.WithPositions.ParseTypeAliasDeclaration));
                f.Register(coord);
                var target = f.Built.Interner.GetOrCreateConstructedType(pair, [f.Built.Type("Int32"), f.Built.Type("String")]);
                f.Builder.Resolver.AliasTarget = alias => alias == coord ? target : null;
                const string spot = "type Spot = new Coord;";
                return name == "Probe.Spot" ? Clone(f, spot) : Clone(f, "type SpotAgain = new Spot;", spot);
            case "Probe.BoxAgain":
                _ = Box(f);
                return Clone(f, "type BoxAgain = new IntBox;", "type IntBox = new Box<int>;");
            case "Probe.BoxesAgain<>":
                _ = Box(f);
                return Clone(f, "type BoxesAgain<W> = new Boxes<W>;", "type Boxes<U> = new Box<U>;");
            case "Probe.SwapBack<,>":
                _ = Pair(f);
                return Clone(f, "type SwapBack<X, Y> = new Swap<Y, X>;", "type Swap<A, B> = new Pair<B, A>;");
            case "Probe.Two":
                var bundle = new ClassType("Bundle<>", "Probe", f.Types, null, ParsedSyntax.Parse("""
                    public class Bundle<params TArgs>
                    {
                        public Bundle() { }
                        public Bundle<TArgs...> Again() { return new Bundle<TArgs...>(); }
                    }
                    """, MistParser.WithPositions.ParseTypeDeclaration));
                f.Register(f.Built.Type("Array<,>"));
                bundle.TypeParametersList.Add(new TypeParameter("TArgs", 0, bundle.Scope, bundle)
                {
                    PackKind = TypePackKind.Unbracketed,
                    IsDependent = true,
                    Domain = f.Built.Interner.GetOrCreateConstructedType(f.Built.Type("Array<,>"),
                        [f.Built.Type("Type"), f.Built.Interner.GetOrCreateUnknownValue(f.Built.Type("Int32"))]),
                });
                f.Register(bundle);
                return Clone(f, "type Two = new Bundle<int, string>;");
            case "Probe.Holding":
                var outer = new ClassType("Outer<>", "Probe", f.Types, null, null);
                _ = DeclarationFragments.Parameter(outer, outer.Scope, "T");
                outer.NestedTypes.Add(new ClassType("Inner", "Probe", outer.Scope, outer, ParsedSyntax.Parse("""
                    public class Inner
                    {
                        public T Held;
                        public Inner(T held) { this.Held = held; }
                    }
                    """, MistParser.WithPositions.ParseTypeDeclaration)));
                f.Register(outer);
                return Clone(f, "type Holding = new Outer<string>.Inner;");
            case "Probe.Parenthesized":
                _ = Point(f);
                return Clone(f, "type Parenthesized = new (Point);");
            case "Probe.Id<>":
                _ = Point(f);
                return Clone(f, "type Id<T> = new Point;");
            default:
                throw new ArgumentOutOfRangeException(nameof(name));
        }
    }

    private static ClassType Tiger(BindingFragments f)
    {
        var cat = HandBuiltModel.Class("Cat");
        var text = f.Built.Type("String");
        cat.FieldsList.Add(new Field("Name", text, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = cat });
        cat.ConstructorsList.Add(new Constructor("Cat", cat, [new Parameter("name", text)], DeclarationFragments.Public) { DeclaringType = cat });
        f.Register(cat);
        var striped = new AbstractType("IStriped", "Probe", f.Types, null, null);
        _ = BindingFragments.Member(striped, "Stripes", f.Built.Type("Int32"));
        f.Register(striped);
        var syntax = ParsedSyntax.Parse("""
            public class Tiger : Cat, IStriped
            {
                public Stripe Pattern;
                public Tiger(string name) : base(name) { this.Pattern = new Stripe(); }
                public int Stripes() { return 100; }
                public string Title() { return this.Name; }
                public Tiger Twin() { return new Tiger(this.Name); }
                public class Stripe { public Stripe() { } }
            }
            """, MistParser.WithPositions.ParseTypeDeclaration);
        var tiger = new ClassType("Tiger", "Probe", f.Types, null, syntax) { BaseType = cat };
        tiger.BaseAbstractTypes.Add(striped);
        var stripe = new ClassType("Stripe", "Probe", tiger.Scope, tiger, null);
        stripe.ConstructorsList.Add(new Constructor("Stripe", stripe, [], DeclarationFragments.Public) { DeclaringType = stripe });
        tiger.NestedTypes.Add(stripe);
        f.Register(tiger);
        return tiger;
    }

    private static StructType Point(BindingFragments f)
    {
        var syntax = ParsedSyntax.Parse("""
            public struct Point
            {
                public int X;
                public Point(int x) { this.X = x; }
                public Point Moved() { return new Point(this.X + 1); }
            }
            """, MistParser.WithPositions.ParseTypeDeclaration);
        var point = new StructType("Point", "Probe", f.Types, null, syntax);
        f.Register(point);
        return point;
    }

    private static ClassType Box(BindingFragments f)
    {
        var syntax = ParsedSyntax.Parse("""
            public class Box<T>
            {
                private T item;
                public Box(T item) { this.item = item; }
                public T Get() { return item; }
                public void Set(T value) { item = value; }
                public Box<T> Again() { return new Box<T>(item); }
                public Box<string> Named() { return new Box<string>("named"); }
            }
            """, MistParser.WithPositions.ParseTypeDeclaration);
        var box = new ClassType("Box<>", "Probe", f.Types, null, syntax);
        var item = DeclarationFragments.Parameter(box, box.Scope, "T");
        box.ConstructorsList.Add(new Constructor("Box<>", box, [new Parameter("item", item)], DeclarationFragments.Public) { DeclaringType = box });
        f.Register(box);
        return box;
    }

    private static StructType Pair(BindingFragments f)
    {
        var syntax = ParsedSyntax.Parse("""
            public struct Pair<A, B>
            {
                public A First;
                public B Second;
                public Pair(A first, B second) { this.First = first; this.Second = second; }
                public Pair<B, A> Flipped() { return new Pair<B, A>(Second, First); }
            }
            """, MistParser.WithPositions.ParseTypeDeclaration);
        var pair = new StructType("Pair<,>", "Probe", f.Types, null, syntax);
        var first = DeclarationFragments.Parameter(pair, pair.Scope, "A");
        var second = DeclarationFragments.Parameter(pair, pair.Scope, "B");
        pair.ConstructorsList.Add(new Constructor("Pair<,>", pair,
            [new Parameter("first", first), new Parameter("second", second)], DeclarationFragments.Public)
        { DeclaringType = pair });
        f.Register(pair);
        return pair;
    }

    private static ConcreteType FrozenNamed(string name)
    {
        var f = new BindingFragments();
        var gauge = new ClassType("Gauge", "Probe", f.Types, null, ParsedSyntax.Parse("""
            public sealed class Gauge
            {
                public int Level;
                public Gauge(int level) { this.Level = level; }
                public int Doubled() { return this.Level * 2; }
            }
            """, MistParser.WithPositions.ParseTypeDeclaration));
        gauge.FieldsList.Add(new Field("Level", f.Built.Type("Int32"), OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = gauge });
        f.Register(gauge);
        const string frozen = "internal readonly type FrozenGauge = new Gauge;";
        if(name == "Probe.Gauge")
        {
            _ = Clone(f, frozen);
            return gauge;
        }

        return name switch
        {
            "Probe.FrozenGauge" => Clone(f, frozen),
            "Probe.FrozenAgain" => Clone(f, "type FrozenAgain = new FrozenGauge;", frozen),
            "Probe.LooseGauge" => Clone(f, "type LooseGauge = new Gauge;", frozen),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };
    }
}