using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class NewtypeDeclarationPairingTests
{
    [Fact]
    public void AnInferredTuplePreservesItsOrderedNewtypeAndIntegerElements()
    {
        var f = new BindingFragments();
        var held = BuildSource(f, "Held<>");
        var kept = BuildClone(f, "Kept<>", "type Kept<K> = new Held<K>;");
        var integer = f.Built.Type("Int32");
        var keptInt = f.Built.Interner.GetOrCreateConstructedType(kept, [integer]);
        var heldInt = f.Built.Interner.GetOrCreateConstructedType(held, [integer]);

        var keptLocal = bindLocal("var kept = new Kept<int>(9);");
        var construction = Assert.IsType<NewExpression>(keptLocal.Initializer);
        Assert.Same(keptInt, keptLocal.Local.Type);
        Assert.Same(keptInt, construction.Type);
        Assert.Same(Assert.Single(kept.ConstructorsList), construction.Constructor);
        assertInteger(Assert.Single(construction.Arguments), 9);

        var tupleLocal = bindLocal("var keptInATuple = (kept, 1);");
        var tuple = Assert.IsType<TupleLiteralExpression>(tupleLocal.Initializer);
        Assert.Collection(tuple.Elements, first =>
        {
            var reference = Assert.IsType<LocalReferenceExpression>(first);
            Assert.Same(keptLocal.Local, reference.Local);
            Assert.Same(keptInt, reference.Type);
        }, second => assertInteger(second, 1));
        var inferred = Assert.IsType<TupleType>(tuple.Type);
        Assert.False(tuple.IsTargetTyped);
        Assert.Equal([keptInt, integer], inferred.ElementTypes);
        Assert.Same(inferred, tupleLocal.Local.Type);

        var destination = bindLocal("(Held<int>, int) leavesAGenericCloneElementwise = keptInATuple;");
        Assert.Same(tupleLocal.Local, Assert.IsType<LocalReferenceExpression>(destination.Initializer).Local);
        Assert.True(ConversionRelation.IsIdentity(
            f.Built.Interner.GetOrCreateTupleType([heldInt, integer]), destination.Local.Type));
        Assert.Empty(f.Diagnostics.ToImmutableArray());

        LocalDeclarationStatement bindLocal(string text)
        {
            return Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
                ParsedSyntax.Statement(text), f.Binding, f.Builder));
        }

        void assertInteger(Expression expression, int expected)
        {
            var literal = Assert.IsType<LiteralExpression>(expression);
            Assert.Same(integer, literal.Type);
            Assert.Equal(expected, Assert.IsType<int>(literal.Value));
        }
    }

    [Theory]
    [InlineData("Int32", "Age", "public type Age = new int;")]
    [InlineData("Int32", "Id<>", "public type Id<T> = new int;")]
    [InlineData("Double", "Meters", "public type Meters = new double;")]
    [InlineData("String", "Label", "public type Label = new string;")]
    [InlineData("Byte", "Small", "public type Small = new byte;")]
    public void TheWrittenLiteralNewtypeCopiesItsResolvedIntrinsicSource(string name, string cloneName, string text)
    {
        var f = new BindingFragments();
        var stub = f.Built.Type(name);
        var node = ParsedSyntax.Parse($"intrinsic public readonly struct {name} {{ }}", MistParser.WithPositions.ParseTypeDeclaration);
        var source = new StructType(name, "Standard", f.Types, null, node) { Assembly = f.Built.Model.AddStandardAssembly() };
        f.Built.Model.ReplaceType(stub, source);
        f.Types.ReplaceTopLevelType(stub, source);
        new ConcreteTypeBuilder(f.Builder, f.Builder.Resolver).Build(source);

        var clone = BuildClone(f, cloneName, text);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(source, clone.CloneSource);
        Assert.Same(source, clone.CloneSourceType);
        Assert.Equal(Accessibility.Public, clone.Modifiers.Accessibility);
        var value = Assert.Single(clone.FieldsList);
        Assert.Equal("Value", value.Name);
        Assert.Same(source, value.Type);
        var entrance = Assert.Single(clone.CastOperatorsList, conversion => conversion is { CopiesClone: true, IsImplicit: false });
        Assert.Same(source, entrance.SourceParameter.Type);
        if(cloneName == "Id<>")
        {
            var open = Assert.IsType<ConstructedType>(entrance.TargetType);
            Assert.Same(clone, open.Definition);
            Assert.Same(Assert.Single(clone.TypeParametersList), Assert.Single(open.TypeArguments));
        }
        else
        {
            Assert.Same(clone, entrance.TargetType);
        }
    }

    [Theory]
    [InlineData("Point", "Position", "type Position = new Point;", true, null)]
    [InlineData("Money", "Cash", "type Cash = new Money;", true, null)]
    [InlineData("Entity", "Actor", "type Actor = new Entity;", false, null)]
    [InlineData("Held<>", "Kept<>", "type Kept<K> = new Held<K>;", true, "0")]
    [InlineData("Pair<,>", "IntPair", "type IntPair = new Pair<int, string>;", true, "Int32,String")]
    [InlineData("Pair<,>", "Swapped<,>", "type Swapped<X, Y> = new Pair<Y, X>;", true, "1,0")]
    [InlineData("Node<>", "Chain<>", "type Chain<T> = new Node<T>;", false, "0")]
    [InlineData("Node<>", "IntChain", "type IntChain = new Node<int>;", false, "Int32")]
    [InlineData("Crate<>", "Crated<>", "type Crated<C> = new Crate<C>;", false, "0")]
    public void TheWrittenNewtypeKeepsItsSourceAndCopySignature(
        string sourceName, string cloneName, string text, bool copyable, string? arguments)
    {
        var f = new BindingFragments();
        var source = BuildSource(f, sourceName);
        var clone = BuildClone(f, cloneName, text);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(source, clone.CloneSource);
        Assert.Equal(source.Modifiers.IsReadonly, clone.Modifiers.IsReadonly);
        var immediate = clone.CloneSourceType;
        if(arguments is null)
        {
            Assert.Same(source, immediate);
        }
        else
        {
            var constructed = Assert.IsType<ConstructedType>(immediate);
            Assert.Same(source, constructed.Definition);
            Assert.Equal(arguments.Split(',').Select(argument => int.TryParse(argument, out var ordinal)
                ? (IMistType)clone.TypeParametersList[ordinal] : f.Built.Type(argument)), constructed.TypeArguments);
        }

        var constructor = Assert.Single(clone.ConstructorsList);
        Assert.Equal(Assert.Single(source.ConstructorsList).ParametersList.Count, constructor.ParametersList.Count);
        if(copyable)
        {
            var exit = Assert.Single(clone.CastOperatorsList, conversion => conversion is { CopiesClone: true, IsImplicit: true });
            var enter = Assert.Single(clone.CastOperatorsList, conversion => conversion is { CopiesClone: true, IsImplicit: false });
            Assert.Same(immediate, exit.TargetType);
            Assert.Same(immediate, enter.SourceParameter.Type);
            Assert.Same(exit.SourceParameter.Type, enter.TargetType);
        }
        else
        {
            Assert.Empty(clone.CastOperatorsList);
            if(sourceName == "Node<>")
            {
                var refusal = Assert.IsType<UnheldCopy>(clone.UnheldCopy);
                Assert.Equal("Next", refusal.Member);
                Assert.Same(Assert.Single(clone.PropertiesList, property => property.Name == "Next").Type, refusal.Renamed);
            }
        }
    }

    [Theory]
    [InlineData("Crated<Entity> entersAnInstanceThatCannotBeCopied = (Crated<Entity>)new Crate<Entity>(entity);", true)]
    [InlineData("Crate<Entity> leavesAnInstanceThatCannotBeCopied = (Crate<Entity>)new Crated<Entity>(entity);", false)]
    public void AGenericDerivedCopyClosesTheSynthesizedSignatureAtTheWrittenCast(string text, bool enters)
    {
        var f = new BindingFragments();
        var crate = BuildSource(f, "Crate<>");
        var crated = BuildClone(f, "Crated<>", "type Crated<C> = new Crate<C>;");
        var entity = BuildSource(f, "Entity");
        var interner = f.Built.Interner;

        Assert.Empty(crated.CastOperatorsList);
        CloneSynthesis.Run([crate, crated, entity], f.Built.Model);
        Assert.True(crate.DerivedClone?.IsDerivedClone);
        NewtypeConversions.SynthesizeDerived(crated, interner);

        var c = Assert.Single(crated.TypeParametersList);
        var openCrate = interner.GetOrCreateConstructedType(crate, [c]);
        var openCrated = interner.GetOrCreateConstructedType(crated, [c]);
        var exit = Assert.Single(crated.CastOperatorsList, op => ReferenceEquals(openCrated, op.SourceParameter.Type));
        var entry = Assert.Single(crated.CastOperatorsList, op => ReferenceEquals(openCrate, op.SourceParameter.Type));
        Assert.Equal(2, crated.CastOperatorsList.Count);
        Assert.All(crated.CastOperatorsList, op => Assert.True(op is { CopiesClone: true, CopiesDerivedClone: true, IsImplicit: false }));
        Assert.Same(openCrate, exit.TargetType);
        Assert.Same(openCrated, entry.TargetType);

        var source = enters ? crate : crated;
        var parameterType = interner.GetOrCreateConstructedType(source, [entity]);
        var targetType = interner.GetOrCreateConstructedType(enters ? crated : crate, [entity]);
        var local = Assert.IsType<LocalReferenceExpression>(f.Local("entity", entity)).Local;
        var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement(text), f.Binding, f.Builder));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(targetType, declaration.Local.Type);
        var cast = Assert.IsType<CastExpression>(declaration.Initializer);
        Assert.Same(enters ? entry : exit, cast.Operator);
        Assert.Same(targetType, cast.TargetType);
        Assert.True(ConversionRelation.IsIdentity(targetType, cast.Type));
        Assert.True(ConversionRelation.IsIdentity(parameterType, cast.ParameterType!));
        var created = Assert.IsType<NewExpression>(cast.Operand);
        Assert.Same(parameterType, created.Type);
        Assert.Same(Assert.Single(source.ConstructorsList), created.Constructor);
        var argument = Assert.IsType<LocalReferenceExpression>(Assert.Single(created.Arguments));
        Assert.Same(local, argument.Local);
        Assert.Same(entity, argument.Type);
    }

    [Fact]
    public void ARepeatedSourceParameterNameBindsItsConstraintToTheFirstClonedParameter()
    {
        var f = new BindingFragments();
        var source = f.BuildClass("Twice<,>", "public class Twice<T, T> where T : class { }");

        var clone = BuildClone(f, "Copy<,>", "type Copy<A, B> = new Twice<A, B>;");

        Assert.Equal("MIST0408", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
        Assert.Equal([1, 0], source.TypeParametersList.Select(parameter => parameter.ConstraintsList.Count));
        Assert.Equal([1, 0], clone.TypeParametersList.Select(parameter => parameter.ConstraintsList.Count));
    }

    private static ConcreteType BuildClone(BindingFragments f, string name, string text)
    {
        var assembly = f.Built.Model.AddSelfAssembly("Probe", isLibrary: true);
        var declaration = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseNewtypeDeclaration);
        var placeholder = new Newtype(name, "Probe", f.Types, null, declaration) { Assembly = assembly };
        TypeParameterPopulator.Populate(placeholder, placeholder.Scope, placeholder, declaration.TypeParams, f.Diagnostics, f.Builder.Domains);
        f.Register(placeholder);
        NewtypeCloner.CloneAll(f.Builder);
        var clone = Assert.IsAssignableFrom<ConcreteType>(f.Built.Model.FindQualifiedType($"Probe.{name}"));
        NewtypeCloner.BindSources([clone], f.Builder);
        new ConcreteTypeBuilder(f.Builder, f.Builder.Resolver).Build(clone);
        NewtypeConversions.Synthesize(clone, f.Built.Interner);
        return clone;
    }

    private static ConcreteType BuildSource(BindingFragments f, string source)
    {
        return source switch
        {
            "Point" => f.BuildStruct(source, "public struct Point { private int hidden; public int X; public Point(int x) { this.X = x; this.hidden = x; } }"),
            "Money" => f.BuildClass(source, "public readonly class Money { public int Amount { get; } public Money(int amount) { this.Amount = amount; } public int ReadPrice() { return Amount; } }"),
            "Entity" => f.BuildClass(source, "public class Entity { public int Id; public Entity(int id) { this.Id = id; } }"),
            "Held<>" => f.BuildClass(source, "public readonly class Held<T> { public T Item { get; } public Held(T item) { this.Item = item; } }"),
            "Pair<,>" => f.BuildStruct(source, "public struct Pair<A, B> { private A first; public B Second; public Pair(A first, B second) { this.first = first; this.Second = second; } }"),
            "Node<>" => f.BuildClass(source, "public readonly class Node<T> { public T Item { get; } public Node<T>? Next { get; } public Node(T item) { this.Item = item; } }"),
            "Crate<>" => f.BuildClass(source, "public class Crate<T> { public T Item; public Crate(T item) { this.Item = item; } }"),
            _ => throw new ArgumentOutOfRangeException(nameof(source)),
        };
    }
}