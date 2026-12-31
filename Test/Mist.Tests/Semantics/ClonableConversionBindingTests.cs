using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class ClonableConversionBindingTests
{
    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Jaguar", null, false, "var entered = (Jaguar)tiger;", "tiger")]
    [InlineData("Jaguar", null, true, "var left = (Tiger)jaguar;", "jaguar")]
    [InlineData("IntCell", "Int32", false, "var enteredFromAConstruction = (IntCell)cell;", "cell")]
    [InlineData("IntCell", "Int32", true, "var leftForAConstruction = (Cell<int>)intCell;", "intCell")]
    [InlineData("Celled", "Int32", false, "var enteredAGenericNewtype = (Celled<int>)cell;", "cell")]
    [InlineData("Celled", "String", false, """var enteredAtAnotherInstance = (Celled<string>)new Cell<string>("s");""", null)]
    [InlineData("Celled", "String", true, "var leftAGenericNewtype = (Cell<string>)celled;", "celled")]
    [InlineData("Chain", null, false, "var aSelfTypedSlotClonedConditionally = (Chain)link;", "link")]
    [InlineData("Chain", null, true, "var aSelfTypedSlotClonedConditionallyBack = (Link)new Chain(1, void);", null)]
    [InlineData("Twig", "Int32", false, "var aSelfTypedSlotClonedUnderAPattern = (Twig<int>)branch;", "branch")]
    [InlineData("Twig", "Int32", true, "var aSelfTypedSlotClonedUnderAPatternBack = (Branch<int>)new Twig<int>(1, void);", null)]
    [InlineData("Step", null, false, "var aReadonlySourceWhoseCopyDoesNotHold = (Step)rung;", "rung")]
    [InlineData("Step", null, true, "var aReadonlySourceWhoseCopyDoesNotHoldBack = (Rung)step;", "step")]
    public void AClosedCastRecordsTheCorrectSidesOwnCopy(string family, string? argument, bool toSource, string statement, string? variable)
    {
        var f = new BindingFragments();
        var fixture = new ClonableCastModel(family, argument, f);
        var (source, clone) = DeclareCopies(fixture, "{ return this; }");
        NewtypeConversions.Synthesize(fixture.Clone, f.Built.Interner);
        Assert.Null(fixture.Clone.UnheldCopy);
        var expectedOperand = toSource ? fixture.CloneType : fixture.SourceType;
        var constructor = variable is null ? fixture.AddOperandConstructor(toSource) : null;
        var local = variable is null ? null : Assert.IsType<LocalReferenceExpression>(f.Local(variable, expectedOperand)).Local;

        var declaration = BindLocal(f, statement);
        var cast = Assert.IsType<CastExpression>(declaration.Initializer);

        Assert.Equal(expectedOperand.FullyQualifiedName, cast.Operand.Type.FullyQualifiedName);
        if(local is not null)
        {
            Assert.Same(local, Assert.IsType<LocalReferenceExpression>(cast.Operand).Local);
        }
        else
        {
            var created = Assert.IsType<NewExpression>(cast.Operand);
            Assert.Same(constructor, created.Constructor);
            Assert.Same(expectedOperand, created.Type);
            Assert.Empty(created.Initializer);
            if(family == "Celled")
            {
                var word = f.Built.Type("String");
                var argumentValue = Assert.IsType<LiteralExpression>(Assert.Single(created.Arguments));
                Assert.Same(word, argumentValue.Type);
                Assert.Equal("s", argumentValue.Value);
                Assert.Same(word, Assert.Single(created.ParameterTypes!));
            }
            else
            {
                var integer = f.Built.Type("Int32");
                var optional = f.Built.Interner.GetOrCreateUnionType([expectedOperand, f.Built.Type("Void")]);
                Assert.Collection(created.Arguments,
                    value =>
                    {
                        var literal = Assert.IsType<LiteralExpression>(value);
                        Assert.Same(integer, literal.Type);
                        Assert.Equal(1, literal.Value);
                    },
                    value =>
                    {
                        var absent = Assert.IsType<VoidLiteralExpression>(value);
                        Assert.Equal(VoidReading.Absence, absent.Reading);
                        Assert.Same(optional, absent.Type);
                    });
                Assert.Equal(new[] { integer, optional }, created.ParameterTypes);
            }
        }

        Assert.Same(toSource ? source : clone, cast.Operator?.ClonesThrough);
        var expectedResult = toSource ? fixture.SourceType : fixture.CloneType;
        Assert.Equal(expectedResult.FullyQualifiedName, cast.Type.FullyQualifiedName);
        Assert.Same(cast.Type, declaration.Local.Type);
        Assert.Equal(expectedOperand.FullyQualifiedName, cast.ParameterType?.FullyQualifiedName);
        Assert.True(cast.Operator!.IsCalled);
        Assert.False(cast.Operator.IsImplicit);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, "var fromAnotherInstance = (Celled<string>)cell;", "cell")]
    [InlineData(true, "var toAnotherInstance = (Cell<int>)celled;", "celled")]
    public void ConversionSelectionKeepsDifferentSourceArgumentsDistinct(bool toSource, string statement, string variable)
    {
        var f = new BindingFragments();
        var fixture = new ClonableCastModel("Celled", "String", f);
        var (_, cloneCopy) = DeclareCopies(fixture, "{ return this; }");
        NewtypeConversions.Synthesize(fixture.Clone, f.Built.Interner);
        var integers = fixture.Close(fixture.Source, "Int32");
        var operand = toSource ? fixture.CloneType : integers;
        var target = toSource ? integers : fixture.CloneType;
        var local = Assert.IsType<LocalReferenceExpression>(f.Local(variable, operand));
        var cast = Assert.IsType<CastExpression>(BindLocal(f, statement).Initializer);

        Assert.Same(local.Local, Assert.IsType<LocalReferenceExpression>(cast.Operand).Local);
        Assert.Same(operand, cast.Operand.Type);
        Assert.Equal(target.FullyQualifiedName, cast.TargetType.FullyQualifiedName);
        if(toSource)
        {
            Assert.Null(cast.Operator);
        }
        else
        {
            Assert.Same(cloneCopy, cast.Operator?.ClonesThrough);
            Assert.Equal(fixture.SourceType.FullyQualifiedName, cast.ParameterType?.FullyQualifiedName);
        }
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Jaguar", null, false, "Jaguar withoutACast = tiger;", "tiger")]
    [InlineData("Celled", "Int32", false, "Celled<int> genericWithoutACast = cell;", "cell")]
    [InlineData("Step", null, true, "Rung aReadonlySourceNoLongerLeavesImplicitly = step;", "step")]
    public void AnExplicitConversionLeavesTheWrittenImplicitCopyUnconverted(
        string family, string? closing, bool toSource, string statement, string variable)
    {
        var f = new BindingFragments();
        var fixture = new ClonableCastModel(family, closing, f);
        _ = DeclareCopies(fixture, "{ return this; }");
        NewtypeConversions.Synthesize(fixture.Clone, f.Built.Interner);
        var operand = toSource ? fixture.CloneType : fixture.SourceType;
        var destination = toSource ? fixture.SourceType : fixture.CloneType;
        var local = Assert.IsType<LocalReferenceExpression>(f.Local(variable, operand));
        var declaration = BindLocal(f, statement);

        Assert.Equal(destination.FullyQualifiedName, declaration.Local.Type.FullyQualifiedName);
        Assert.Same(local.Local, Assert.IsType<LocalReferenceExpression>(declaration.Initializer).Local);
        Assert.Same(operand, declaration.Initializer!.Type);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Actor", "var noCopy = (Actor)entity;", "entity", false)]
    [InlineData("Actor", "var noCopyBack = (Entity)new Actor();", null, true)]
    [InlineData("Margay", "var inheritedCopyOnly = (Margay)ocelot;", "ocelot", false)]
    public void AWrittenCastHasNoSelectedCopyWhenTheSourceLacksItsOwn(
        string family, string statement, string? variable, bool toSource)
    {
        var f = new BindingFragments();
        var fixture = new ClonableCastModel(family, fragments: f);
        if(fixture.Source.BaseType is ClassType parent)
        {
            _ = DeclareCopy(parent, fixture.Built, "{ return this; }");
        }

        NewtypeConversions.Synthesize(fixture.Clone, f.Built.Interner);
        var target = toSource ? fixture.Source : fixture.Clone;
        var operand = toSource ? fixture.Clone : fixture.Source;
        var constructor = variable is null ? fixture.AddOperandConstructor(toSource) : null;
        var local = variable is null ? null : Assert.IsType<LocalReferenceExpression>(f.Local(variable, operand)).Local;

        var cast = Assert.IsType<CastExpression>(BindLocal(f, statement).Initializer);
        Assert.Same(target, cast.TargetType);
        Assert.Same(operand, cast.Operand.Type);
        if(local is null)
        {
            var created = Assert.IsType<NewExpression>(cast.Operand);
            Assert.Same(constructor, created.Constructor);
            Assert.Empty(created.Arguments);
            Assert.Empty(created.ParameterTypes!);
            Assert.Empty(created.Initializer);
        }
        else
        {
            Assert.Same(local, Assert.IsType<LocalReferenceExpression>(cast.Operand).Local);
        }

        Assert.Null(cast.Operator);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Actor")]
    [InlineData("Margay")]
    public void NoOwnCopyProducesNoConversionOperators(string family)
    {
        var fixture = new ClonableCastModel(family);
        if(fixture.Source.BaseType is ClassType parent)
        {
            _ = DeclareCopy(parent, fixture.Built, "{ return this; }");
        }

        NewtypeConversions.Synthesize(fixture.Clone, fixture.Built.Interner);

        Assert.Empty(fixture.Clone.CastOperatorsList);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACastToAConstructedSource_RunsItsCloneWithTheArgumentsInPlace()
    {
        var f = new BindingFragments();
        var fixture = new ClonableCastModel("IntCell", "Int32", f);
        var (source, _) = DeclareCopies(fixture, "{ return new Cell<T>(); }");
        Constructor(fixture.Source, fixture.SourceType);
        NewtypeConversions.Synthesize(fixture.Clone, f.Built.Interner);
        NewtypeConversions.Bind(fixture.Clone, f.Builder);
        var conversion = Assert.Single(fixture.Clone.CastOperatorsList, operation => operation.ClonesThrough == source);
        var copy = Assert.IsType<ReturnStatement>(Assert.Single(conversion.Body!.Statements)).Value;

        Assert.Same(fixture.SourceType, conversion.TargetType);
        Assert.Equal("Probe.Cell<Int32>", conversion.TargetType.FullyQualifiedName);
        Assert.Same(fixture.SourceType, Assert.IsType<NewExpression>(copy).Type);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Chain", false)]
    [InlineData("Chain", true)]
    [InlineData("Twig", false)]
    [InlineData("Twig", true)]
    [InlineData("Step", false)]
    [InlineData("Step", true)]
    public void ACloneOfTheOperandWithinAConversionUsesThatConversion(string family, bool toSource)
    {
        var f = new BindingFragments();
        var pattern = family == "Twig";
        var fixture = new ClonableCastModel(family, pattern ? "Int32" : null, f);
        var source = fixture.Source;
        var clone = fixture.Clone;
        var targetName = toSource ? source.Name : clone.Name;
        var targetSpelling = pattern ? targetName[..^2] + "<T>" : targetName;
        var body = family switch
        {
            "Twig" => $$"""{ if(this.Next is {{targetSpelling}} next) { return new {{targetSpelling}}(1, next.Clone()); } return new {{targetSpelling}}(1, void); }""",
            "Step" => $$"""{ return new {{targetSpelling}}(this.Item, this.Next?.Clone()); }""",
            _ => $$"""{ return new {{targetSpelling}}(1, this.Next?.Clone()); }""",
        };
        var (sourceMethod, cloneMethod) = DeclareCopies(fixture, body);
        var sourceType = OwnType(source, f.Built);
        var cloneType = OwnType(clone, f.Built);
        var sourceNext = optional(sourceType);
        var cloneNext = optional(cloneType);
        if(family != "Step")
        {
            source.FieldsList.Add(new Field("Next", sourceNext, default, DeclarationFragments.Public) { DeclaringType = source });
            clone.FieldsList.Add(new Field("Next", cloneNext, default, DeclarationFragments.Public) { DeclaringType = clone });
        }

        var element = f.Built.Type("Int32");
        Constructor(source, sourceType, element, sourceNext);
        Constructor(clone, cloneType, element, cloneNext);
        NewtypeConversions.Synthesize(clone, f.Built.Interner);
        NewtypeConversions.Bind(clone, f.Builder);
        var into = Assert.Single(clone.CastOperatorsList, operation => operation.ClonesThrough == (toSource ? sourceMethod : cloneMethod));

        Assert.Null(into.BindingFailure);
        var returns = pattern
            ? Assert.IsType<ReturnStatement>(Assert.Single(Assert.IsType<IfStatement>(into.Body!.Statements[0]).ThenBranch.Statements))
            : Assert.IsType<ReturnStatement>(Assert.Single(into.Body!.Statements));
        var construction = Assert.IsType<NewExpression>(returns.Value);
        var cast = Assert.IsType<CastExpression>(construction.Arguments[1]);
        Assert.Same(into, cast.Operator);
        Assert.Equal(!pattern, cast.IsConditional);
        Assert.Same(into.TargetType, cast.TargetType);

        if(family == "Step")
        {
            var next = Assert.IsType<MemberAccessExpression>(cast.Operand);
            var property = Assert.IsType<PropertyResult>(next.Member).Property;
            var operandType = toSource ? clone : source;
            Assert.Same(operandType.PropertiesList.Single(slot => slot.Name == "Next"), property);
            Assert.Same(operandType, Assert.IsType<ThisExpression>(next.Receiver).Type);
            Assert.Same(operandType, OptionalUnion.InnerType(next.Type));
            Assert.Same(into.TargetType, OptionalUnion.InnerType(cast.Type));
        }

        IMistType optional(IMistType type)
        {
            return f.Built.Interner.GetOrCreateUnionType([type, f.Built.Type("Void")]);
        }
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, "var renamedField = (Puma)lion;", "lion")]
    [InlineData(true, "var renamedFieldBack = (Lion)puma;", "puma")]
    public void ACopyBodyRetainsTheRenamedMateDestination(bool toSource, string statement, string variable)
    {
        var f = new BindingFragments();
        var fixture = new ClonableCastModel("Puma", fragments: f);
        var result = toSource ? fixture.Source : fixture.Clone;
        var operand = toSource ? fixture.Clone : fixture.Source;
        var (sourceClone, renamedClone) = DeclareCopies(fixture, $"{{ return new {result.Name} {{ Mate = Mate }}; }}");
        fixture.Source.FieldsList.Add(mate(fixture.Source));
        fixture.Clone.FieldsList.Add(mate(fixture.Clone));
        Constructor(fixture.Source, fixture.Source);
        Constructor(fixture.Clone, fixture.Clone);
        NewtypeConversions.Synthesize(fixture.Clone, f.Built.Interner);
        NewtypeConversions.Bind(fixture.Clone, f.Builder);
        var called = Assert.Single(fixture.Clone.CastOperatorsList, cast => cast.ClonesThrough == (toSource ? sourceClone : renamedClone));

        var local = Assert.IsType<LocalReferenceExpression>(f.Local(variable, operand));
        var cast = Assert.IsType<CastExpression>(BindLocal(f, statement).Initializer);
        Assert.Same(called, cast.Operator);
        Assert.Same(local.Local, Assert.IsType<LocalReferenceExpression>(cast.Operand).Local);
        Assert.Same(result, cast.TargetType);
        Assert.Null(called.BindingFailure);
        var returned = Assert.IsType<ReturnStatement>(Assert.Single(called.Body!.Statements));
        var creation = Assert.IsType<NewExpression>(returned.Value);
        var assignment = Assert.Single(creation.Initializer);
        Assert.Same(result, Assert.IsType<FieldResult>(assignment.Member).Field.DeclaringType);
        Assert.Same(operand, Assert.IsType<FieldReferenceExpression>(assignment.Value).Field.DeclaringType);
        Assert.Same(f.Built.Interner.GetOrCreateUnionType([result, f.Built.Type("Void")]), assignment.TargetType);

        Field mate(ClassType owner)
        {
            return new Field("Mate", f.Built.Interner.GetOrCreateUnionType([owner, f.Built.Type("Void")]), default, DeclarationFragments.Public)
            {
                DeclaringType = owner,
            };
        }
    }

    private static LocalDeclarationStatement BindLocal(BindingFragments f, string statement)
    {
        var bound = StatementBinder.BindStatement(ParsedSyntax.Statement(statement), f.Binding, f.Builder);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        return Assert.IsType<LocalDeclarationStatement>(bound);
    }

    private static (Method Source, Method Clone) DeclareCopies(ClonableCastModel fixture, string body)
    {
        var source = DeclareCopy(fixture.Source, fixture.Built, body);
        var clone = new Method("Clone", OwnType(fixture.Clone, fixture.Built), [], DeclarationFragments.Public)
        {
            DeclaringType = fixture.Clone,
            Scope = fixture.Clone.Scope,
            Body = source.Body,
            DeclarationNode = source.DeclarationNode,
        };
        fixture.Clone.MethodsList.Add(clone);

        if(fixture.Clone.Name == "Step")
        {
            foreach(var owner in new[] { fixture.Source, fixture.Clone })
            {
                var next = fixture.Built.Interner.GetOrCreateUnionType([owner, fixture.Built.Type("Void")]);
                AddGetOnlyProperty(owner, "Item", fixture.Built.Type("Int32"));
                AddGetOnlyProperty(owner, "Next", next);
            }
        }

        return (source, clone);
    }

    private static void AddGetOnlyProperty(ClassType owner, string name, IMistType type)
    {
        owner.PropertiesList.Add(new Property(name, type, DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
        });
    }

    private static Method DeclareCopy(ClassType owner, HandBuiltModel model, string body)
    {
        var syntax = Assert.IsType<BlockStatementStatementNode>(ParsedSyntax.Statement(body));
        var self = OwnType(owner, model);
        var clonable = new AbstractType("IClonable<>", "Standard", null, null, null);
        owner.BaseAbstractTypes.Add(model.Interner.GetOrCreateConstructedType(clonable, [self]));
        var method = new Method("Clone", self, [], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Scope = owner.Scope,
            Body = new Block(syntax.BlockStatement),
            DeclarationNode = syntax,
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private static IMistType OwnType(ClassType type, HandBuiltModel model)
    {
        return type.TypeParametersList.Count == 0 ? type : model.Interner.GetOrCreateConstructedType(type, type.TypeParametersList);
    }

    private static void Constructor(ClassType owner, IMistType returns, params IMistType[] parameters)
    {
        owner.ConstructorsList.Add(new Constructor(owner.Name, returns,
            parameters.Select((type, i) => new Parameter($"p{i}", type)).ToList(), DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Scope = owner.Scope,
        });
    }
}