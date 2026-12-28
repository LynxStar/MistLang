// A conversion running a Clone body (newtypes spec Requirement 10.1) IS that clone, so cloning its result
// again runs a second Clone and allocates twice; a newtype's field-by-field copy shares the operand's
// fields and still needs one.

using Mist.Generated;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

using static Mist.Tests.Helpers.BindingFragments;

namespace Mist.Tests.Semantics;

public sealed class OwnedProvenanceTests
{
    private static readonly CloneDerivation NoClones = new([]);

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void OnlyOwnedLocalsCloneSharedInitializers(bool owned, bool viaOwnedLocal)
    {
        var f = new BindingFragments();
        var type = Config(false);
        var shared = DeclareShared(f, type);

        LocalDeclarationStatement declare(string name, LocalVariable source)
        {
            var statement = new VariableDeclarationStatementStatementNode
            {
                VariableDeclaration = new TypedVariableDeclarationVariableDeclarationStatementNode
                {
                    OwnershipSpecifier = owned ? new OwnedSpecifierOwnershipSpecifierNode() : null,
                    Type = TypeName("Config"),
                    Name = Token(name),
                    Initializer = Expression(Identifier(source.Name)),
                },
            };

            var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(statement, f.Binding, f.Builder));
            Assert.Empty(f.Diagnostics.Admitted);
            Assert.Same(type, declaration.Local.Type);
            Assert.Equal(owned ? OwnershipKind.Owned : OwnershipKind.Unrestricted, declaration.Local.Ownership);
            var value = owned && source == shared ? Assert.IsType<CloneExpression>(declaration.Initializer).Source : declaration.Initializer;
            Assert.Same(source, Assert.IsType<LocalReferenceExpression>(value).Local);
            return declaration;
        }

        var source = viaOwnedLocal ? declare("a", shared).Local : shared;
        _ = declare("c", source);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("new")]
    [InlineData("Clone")]
    [InlineData("Bare.Clone")]
    [InlineData("Produce")]
    public void OwnedResultsAreNotClonedAgain(string origin)
    {
        var type = Config(origin == "Bare.Clone");
        var shared = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("shared", type));
        Expression source = origin switch
        {
            "new" => new NewExpression(HandBuiltModel.Node(), type, [], null, [], []),
            "Clone" or "Bare.Clone" => UsesFragments.Call(Assert.Single(type.MethodsList), shared),
            "Produce" => UsesFragments.Call(new Method("Produce", type, [], DeclarationFragments.Public with { IsStatic = true, IsOwned = true })
            {
                DeclaringType = HandBuiltModel.Class("Sink"),
            }, null),
            _ => throw new ArgumentOutOfRangeException(nameof(origin)),
        };

        Assert.Same(source, OwnedProvenance.At(NoClones, OwnershipKind.Owned, source));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("TakesOwned", true)]
    [InlineData("Vault", true)]
    [InlineData("TakesPlain", false)]
    public void OnlyOwnedParametersCloneSharedArguments(string name, bool owned)
    {
        var f = new BindingFragments();
        var type = Config(false);
        var shared = DeclareShared(f, type);
        var parameter = new Parameter("c", type, new ParameterModifier(false, false, owned ? OwnershipKind.Owned : OwnershipKind.Unrestricted));
        var arguments = Arguments(Expression(Identifier("shared")));
        Expression argument;
        if(name == "Vault")
        {
            var vault = HandBuiltModel.Class(name);
            var constructor = new Constructor(name, vault, [parameter], DeclarationFragments.Public) { DeclaringType = vault };
            vault.ConstructorsList.Add(constructor);
            f.Register(vault);

            var creation = Assert.IsType<NewExpression>(f.Bind(new ObjectCreationExpressionPrimaryNode { Type = Name(name), Arguments = arguments }));
            Assert.Same(constructor, creation.Constructor);
            argument = Assert.Single(creation.Arguments);
        }
        else
        {
            var sink = HandBuiltModel.Class("Sink");
            var method = new Method(name, f.Built.Type("Void"), [parameter], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = sink };
            sink.MethodsList.Add(method);
            f.Register(sink);

            var call = Assert.IsType<InvocationExpression>(f.Bind(Identifier("Sink"),
                new MemberAccessSuffixPostfixSuffixNode { Name = Token(name) },
                new InvocationSuffixPostfixSuffixNode { Arguments = arguments }));
            Assert.Same(method, call.Method);
            argument = Assert.Single(call.Arguments);
        }

        Assert.Empty(f.Diagnostics.Admitted);
        var source = owned ? Assert.IsType<CloneExpression>(argument).Source : argument;
        Assert.Same(shared, Assert.IsType<LocalReferenceExpression>(source).Local);
    }

    private static LocalVariable DeclareShared(BindingFragments f, ClassType type)
    {
        f.Register(type);
        var statement = new VariableDeclarationStatementStatementNode
        {
            VariableDeclaration = new InferredVariableDeclarationVariableDeclarationStatementNode
            {
                Name = Token("shared"),
                Initializer = Expression(new ObjectCreationExpressionPrimaryNode { Type = Name(type.Name) }),
            },
        };
        var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(statement, f.Binding, f.Builder));
        Assert.Same(type, Assert.IsType<NewExpression>(declaration.Initializer).Type);
        Assert.Equal(OwnershipKind.Unrestricted, declaration.Local.Ownership);
        return declaration.Local;
    }

    private static ClassType Config(bool bare)
    {
        var type = HandBuiltModel.Class(bare ? "Bare" : "Config");
        type.MethodsList.Add(new Method("Clone", type, [], DeclarationFragments.Public with { IsOwned = !bare }) { DeclaringType = type });
        return type;
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("clone-through")]
    [InlineData("declared-owned")]
    public void AConversionThatHandsOverAnOwnedValue_IsNotClonedAgainAtAnOwnedDestination(string conversion)
    {
        var types = new Types();
        var cast = types.Cast(conversion);

        Assert.Same(cast, OwnedProvenance.At(NoClones, OwnershipKind.Owned, cast));
        Assert.Same(cast, Assert.Single(OwnedProvenance.AtParameters(NoClones, [cast], [new Parameter("taken", cast.Type, new ParameterModifier(false, false, OwnershipKind.Owned))])));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("copy")]
    [InlineData("declared")]
    public void AConversionThatHandsOverNoOwnedValue_IsClonedOnceAtAnOwnedDestination(string conversion)
    {
        var types = new Types();
        var cast = types.Cast(conversion);

        Assert.Same(cast, Assert.IsType<CloneExpression>(OwnedProvenance.At(NoClones, OwnershipKind.Owned, cast)).Source);
        Assert.Same(cast, OwnedProvenance.At(NoClones, OwnershipKind.Unrestricted, cast));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnImplicitConversionDeclaringAnOwnedResult_IsOwnedProvenanceAsACastOfItIs()
    {
        var types = new Types();
        var called = types.Declared(owned: true);
        var conversion = new ImplicitConversionExpression(HandBuiltModel.Node(), Types.Operand(called.SourceParameter.Type), called.TargetType,
            [new ConversionFunction(called, called.SourceParameter.Type, called.TargetType)]);

        Assert.Same(conversion, OwnedProvenance.At(NoClones, OwnershipKind.Owned, conversion));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void AnOwnedDestinationTakesANewtypeConversionResultWithoutTakingItsSourceAgain(
        bool structure, bool leased, bool moved)
    {
        var f = new UsesFragments();
        var type = structure ? (IMistType)f.Blade : f.F.Engine;
        var wrapped = HandBuiltModel.Newtype("Wrapped", (MistType)type);
        var convert = new CastOperator(wrapped, new Parameter("value", type), false, new MemberModifiers { IsStatic = true }) { CopiesClone = true };
        var source = leased ? CheckFragments.Lent("source", "readonly ref", type) : new LocalVariable("source", type) { Ownership = OwnershipKind.Owned };
        var cast = new CastExpression(HandBuiltModel.Node(), UsesFragments.Ref(source), wrapped, [new ConversionFunction(convert, type, wrapped)], wrapped);
        var result = new LocalVariable("result", wrapped) { Ownership = OwnershipKind.Owned };
        var inspect = f.Static("Inspect", f.F.Int32, UsesFragments.Taking("readonly ref", type));
        Statement[] initial = leased ? [] : [new LocalDeclarationStatement(source, UsesFragments.New(type, null, []))];
        var later = new LocalReferenceExpression(HandBuiltModel.Node(37), source);
        var body = HandBuiltModel.Block([
            .. initial,
            new LocalDeclarationStatement(result, cast),
            new ExpressionStatement(UsesFragments.Call(inspect, null, later)),
        ]);

        var findings = f.F.Model.Analyze(new OwnershipCheckAnalyzer(), body, [.. f.F.Types, f.Blade, wrapped]);

        if(moved)
        {
            var diagnostic = Assert.Single(findings);
            Assert.Equal("MIST0227", diagnostic.Number.Value);
            Assert.Equal(38, diagnostic.Position().Start.Column);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    /// <summary>
    /// Owned-fields Requirement 2.3: an owned field read through a holder that neither owns nor leases
    /// it is copied into any destination that keeps the value, and left alone where the destination
    /// aliases it -- a lease or a reference -- or where the holder is owned, which is a move instead.
    /// </summary>
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(OwnershipKind.Unrestricted, false, OwnershipKind.Unrestricted, true)]
    [InlineData(OwnershipKind.Owned, false, OwnershipKind.Unrestricted, true)]
    [InlineData(OwnershipKind.Frozen, false, OwnershipKind.Unrestricted, false)]
    [InlineData(OwnershipKind.Borrowed, false, OwnershipKind.Unrestricted, false)]
    [InlineData(OwnershipKind.Unrestricted, true, OwnershipKind.Unrestricted, false)]
    [InlineData(OwnershipKind.Unrestricted, false, OwnershipKind.Owned, false)]
    public void AnOwnedFieldReadThroughASharedHolder_IsClonedWhereTheDestinationKeepsIt(
        OwnershipKind destination, bool byReference, OwnershipKind holder, bool cloned)
    {
        var holders = new Holders();
        var read = holders.Read(holder);

        var bound = OwnedProvenance.At(NoClones, destination, read, byReference);

        Assert.Equal(cloned, bound is CloneExpression);
        Assert.Same(read, cloned ? ((CloneExpression)bound).Source : bound);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("owned-field", OwnershipKind.Owned)]
    [InlineData("plain-field", OwnershipKind.Unrestricted)]
    [InlineData("owned-local", OwnershipKind.Owned)]
    [InlineData("ref-local", OwnershipKind.Unrestricted)]
    public void AStoreIsReadAtTheTierItsSlotPromises(string slot, OwnershipKind expected)
    {
        Assert.Equal(expected, OwnedProvenance.OwnershipOf(new Holders().Slot(slot)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AStoreThroughARefLocalOfAnOwnedValueIsAStoreIntoTheOwnedSlotItAliases()
    {
        var gear = HandBuiltModel.OwnedClass("Gear");
        var alias = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("r", gear) { IsRef = true });
        var view = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("v", gear) { IsRef = true, IsReadonly = true });

        Assert.Equal(OwnershipKind.Owned, OwnedProvenance.OwnershipOf(alias, NoClones));
        Assert.Equal(OwnershipKind.Unrestricted, OwnedProvenance.OwnershipOf(view, NoClones));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("owned-field", OwnershipKind.Owned)]
    [InlineData("owned-local", OwnershipKind.Owned)]
    [InlineData("ref-local", OwnershipKind.Unrestricted)]
    public void AStoreIsReadAtTheTierItsSlotPromisesInAnOwnedHolder(string slot, OwnershipKind expected)
    {
        var thing = HandBuiltModel.Class("Thing");
        thing.MethodsList.Add(new Method("Clone", thing, [], default) { DeclaringType = thing });
        var holder = HandBuiltModel.OwnedClass("Holder");
        var item = new Field("Item", thing, OwnershipKind.Owned, default) { DeclaringType = holder };
        holder.FieldsList.Add(item);
        var h = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("h", holder));
        Expression target = slot switch
        {
            "owned-field" => new MemberAccessExpression(HandBuiltModel.Node(), h, item.Name, item.Type, member: new FieldResult(item, holder, [])),
            "owned-local" => new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("o", thing) { Ownership = OwnershipKind.Owned }),
            _ => new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("r", thing) { IsRef = true, Ownership = OwnershipKind.Owned }),
        };

        Assert.Equal(expected, OwnedProvenance.OwnershipOf(target, NoClones));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("linear")]
    [InlineData("affine")]
    [InlineData("unmarked subclass")]
    [InlineData("owned tuple element")]
    public void AStoreIntoAFieldOfANewlyOwnedTypeIsReadAsOwned(string slot)
    {
        var f = new OwnedSlotFragments();
        var pair = OwnedSlotFragments.Tuple(f.Engine, f.Int32);
        var (holder, field) = slot switch
        {
            "linear" => (f.Rig, f.First),
            "affine" => (f.Pass, f.Held),
            "unmarked subclass" => (f.Dog, f.Collar),
            _ => ((IMistType)pair, pair.PositionalFields[0]),
        };
        var target = OwnedSlotFragments.Access(OwnedSlotFragments.Ref(new LocalVariable("h", holder)), field);

        Assert.Equal(OwnershipKind.Owned, OwnedProvenance.OwnershipOf(target, f.Clones()));
    }

    private sealed class Holders
    {
        private readonly ClassType thing = HandBuiltModel.Class("Thing");
        private readonly ClassType holder = HandBuiltModel.Class("Holder");
        private readonly Field item;
        private readonly Field plain;

        public Holders()
        {
            thing.MethodsList.Add(new Method("Clone", thing, [], new MemberModifiers { IsOwned = true }) { DeclaringType = thing });
            item = new Field("Item", thing, OwnershipKind.Owned, default) { DeclaringType = holder };
            plain = new Field("Plain", thing, OwnershipKind.Unrestricted, default) { DeclaringType = holder };
            holder.FieldsList.AddRange([item, plain]);
        }

        public MemberAccessExpression Read(OwnershipKind holding)
        {
            var local = new LocalVariable("h", holder) { Ownership = holding };
            return Access(new LocalReferenceExpression(HandBuiltModel.Node(), local), item);
        }

        public Expression Slot(string slot)
        {
            var h = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("h", holder));

            return slot switch
            {
                "owned-field" => Access(h, item),
                "plain-field" => Access(h, plain),
                "owned-local" => new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("o", thing) { Ownership = OwnershipKind.Owned }),
                _ => new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("r", thing) { IsRef = true, Ownership = OwnershipKind.Owned }),
            };
        }

        private MemberAccessExpression Access(Expression receiver, Field field)
        {
            return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, holder, []));
        }
    }

    private sealed class Types
    {
        private readonly ClassType node = HandBuiltModel.Class("Node");
        private readonly ClassType copy = HandBuiltModel.Class("Copy");
        private readonly ClassType money = HandBuiltModel.Class("Money");
        private readonly ClassType cash = HandBuiltModel.Class("Cash");
        private readonly Method nodeClone;

        public Types()
        {
            var modifiers = new MemberModifiers { IsOwned = true };
            nodeClone = new Method("Clone", node, [], modifiers) { DeclaringType = node };
            node.MethodsList.Add(nodeClone);
            copy.MethodsList.Add(new Method("Clone", copy, [], modifiers) { DeclaringType = copy });
            copy.CloneSource = node;
            copy.CloneSourceType = node;
            money.Modifiers = new MemberModifiers { IsReadonly = true };
            cash.MethodsList.Add(new Method("Clone", cash, [], modifiers) { DeclaringType = cash });
            cash.CloneSource = money;
            cash.CloneSourceType = money;
        }

        public CastExpression Cast(string conversion)
        {
            var called = conversion switch
            {
                "clone-through" => new CastOperator(copy, new Parameter("value", node), false, default) { DeclaringType = copy, ClonesThrough = nodeClone },
                "copy" => new CastOperator(cash, new Parameter("value", money), false, default) { DeclaringType = cash, CopiesClone = true },
                "declared-owned" => Declared(owned: true),
                _ => Declared(owned: false),
            };

            return new CastExpression(HandBuiltModel.Node(), Operand(called.SourceParameter.Type), called.TargetType,
                [new ConversionFunction(called, called.SourceParameter.Type, called.TargetType)], called.TargetType);
        }

        public CastOperator Declared(bool owned)
        {
            var celsius = HandBuiltModel.Class("Celsius");
            return new CastOperator(copy, new Parameter("value", celsius), false, new MemberModifiers { IsStatic = true, IsOwned = owned }) { DeclaringType = celsius };
        }

        public static LocalReferenceExpression Operand(IMistType type)
        {
            var source = new LocalVariable("source", type) { Parameter = new Parameter("source", type) };
            return new LocalReferenceExpression(HandBuiltModel.Node(), source);
        }
    }
}