using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed partial class ClonableConversionBindingTests
{
    private static ClonableCastModel WrittenClone(BindingFragments f, string family, string? closing = null)
    {
        var declaration = family switch
        {
            "Jaguar" => "public type Jaguar = new Tiger;",
            "IntCell" => "public type IntCell = new Cell<int>;",
            "Celled" => "public type Celled<C> = new Cell<C>;",
            "Chain" => "public type Chain = new Link;",
            "Twig" => "public type Twig<T> = new Branch<T>;",
            "Step" => "public type Step = new Rung;",
            "Actor" => "public type Actor = new Entity;",
            "Margay" => "public type Margay = new Ocelot;",
            "Puma" => "public type Puma = new Lion;",
            _ => throw new ArgumentOutOfRangeException(nameof(family)),
        };
        var fixture = new ClonableCastModel(family, closing, f, declaration, WrittenCloneSource(family));
        var clone = fixture.Clone;
        BuildCloneMembers(f, fixture);
        Assert.Same(fixture.Source, clone.CloneSource);
        if(fixture.Source.TypeParametersList.Count == 0)
        {
            Assert.Same(fixture.Source, clone.CloneSourceType);
        }
        else
        {
            var source = Assert.IsType<ConstructedType>(clone.CloneSourceType);
            Assert.Same(fixture.Source, source.Definition);
            Assert.Same(family == "IntCell" ? f.Built.Type("Int32") : (IMistType)Assert.Single(clone.TypeParametersList),
                Assert.Single(source.TypeArguments));
        }

        return fixture;
    }

    private static void BuildCloneMembers(BindingFragments f, ClonableCastModel fixture)
    {
        var clonable = new AbstractType("IClonable<>", "Standard", f.Types, null, null);
        var slot = DeclarationFragments.Parameter(clonable, clonable.Scope, "T");
        _ = BindingFragments.Member(clonable, "Clone", slot);
        f.Register(clonable);
        var builder = new ConcreteTypeBuilder(f.Builder, f.Builder.Resolver);
        switch(fixture.Source.Name)
        {
            case "Tiger":
                declare("Cat", """
                    public class Cat
                    {
                        protected int lives;
                        public Cat() { this.lives = 9; }
                    }
                    """);
                break;
            case "Entity":
            case "Ocelot":
                declare("Feline", """
                    public class Feline : IClonable<Feline>
                    {
                        public Feline() { }
                        public Feline Clone() { return new Feline(); }
                    }
                    """);
                if(fixture.Source.Name == "Entity")
                {
                    declare("Ocelot", "public class Ocelot : Feline { public Ocelot() : base() { } }");
                }

                break;
        }

        builder.Build(fixture.Source);
        builder.Build(fixture.Clone);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        if(fixture.Source.Name is "Entity" or "Ocelot")
        {
            Assert.Empty(fixture.Source.BaseAbstractTypes);
            Assert.Empty(fixture.Clone.BaseAbstractTypes);
        }
        else
        {
            Assert.Same(OwnType(fixture.Source, f.Built), Assert.Single(Assert.IsType<ConstructedType>(Assert.Single(fixture.Source.BaseAbstractTypes)).TypeArguments));
            Assert.Same(OwnType(fixture.Clone, f.Built), Assert.Single(Assert.IsType<ConstructedType>(Assert.Single(fixture.Clone.BaseAbstractTypes)).TypeArguments));
        }

        if(fixture.Source.Name is "Tiger" or "Ocelot")
        {
            var baseName = fixture.Source.Name == "Tiger" ? "Cat" : "Feline";
            Assert.Same(f.Built.Model.TypesByFQN["Probe." + baseName], fixture.Source.BaseType);
            Assert.Same(fixture.Source.BaseType, fixture.Clone.BaseType);
        }

        Assert.Equal(fixture.Source.Name == "Rung", fixture.Source.Modifiers.IsReadonly);
        Assert.Equal(fixture.Source.Modifiers.IsReadonly, fixture.Clone.Modifiers.IsReadonly);

        void declare(string name, string text)
        {
            var declaration = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseTypeDeclaration);
            var type = new ClassType(name, "Probe", f.Types, null, declaration);
            f.Register(type);
            builder.Build(type);
        }
    }

    private static BodyTypeTypeDeclarationNode WrittenCloneSource(string family)
    {
        var text = family switch
        {
            "IntCell" or "Celled" => """
                public class Cell<T> : IClonable<Cell<T>>
                {
                    private static int made = 0;
                    private T content;

                    public Cell(T content) { this.content = content; }

                    public Cell<T> Clone()
                    {
                        made = made + 1;
                        return new Cell<T>(content);
                    }
                }
                """,
            "Chain" => """
                public class Link : IClonable<Link>
                {
                    public int Item;
                    public Link? Next;

                    public Link(int item, Link? next)
                    {
                        this.Item = item;
                        this.Next = next;
                    }

                    public Link Clone()
                    {
                        return new Link(this.Item, this.Next?.Clone());
                    }
                }
                """,
            "Twig" => """
                public class Branch<T> : IClonable<Branch<T>>
                {
                    public T Item;
                    public Branch<T>? Next;

                    public Branch(T item, Branch<T>? next)
                    {
                        this.Item = item;
                        this.Next = next;
                    }

                    public Branch<T> Clone()
                    {
                        if(this.Next is Branch<T> next)
                        {
                            return new Branch<T>(this.Item, next.Clone());
                        }

                        Branch<T>? end = void;
                        return new Branch<T>(this.Item, end);
                    }
                }
                """,
            "Step" => """
                public readonly class Rung : IClonable<Rung>
                {
                    public int Item { get; }
                    public Rung? Next { get; }

                    public Rung(int item, Rung? next)
                    {
                        this.Item = item;
                        this.Next = next;
                    }

                    public Rung Clone()
                    {
                        return new Rung(this.Item, this.Next?.Clone());
                    }
                }
                """,
            "Actor" => """
                public class Entity
                {
                    public Ocelot? Pet;
                    public Entity() { }
                }
                """,
            "Margay" => "public class Ocelot : Feline { public Ocelot() : base() { } }",
            "Puma" => """
                public class Lion : IClonable<Lion>
                {
                    public Lion? Mate;
                    public Lion() { }
                    public Lion Clone() { return new Lion { Mate = Mate }; }
                }
                """,
            "Jaguar" => """
                public class Tiger : Cat, IClonable<Tiger>
                {
                    private static int made = 0;
                    private int stripes;

                    public string Name { get; set; }

                    public Tiger(string name, int stripes) : base()
                    {
                        this.Name = name;
                        this.stripes = stripes;
                    }

                    public Tiger Clone()
                    {
                        made = made + 1;
                        return new Tiger(Name, lives) { stripes = this.stripes };
                    }
                }
                """,
            _ => throw new ArgumentOutOfRangeException(nameof(family)),
        };
        return Assert.IsType<BodyTypeTypeDeclarationNode>(ParsedSyntax.Parse(text, MistParser.WithPositions.ParseTypeDeclaration));
    }
}