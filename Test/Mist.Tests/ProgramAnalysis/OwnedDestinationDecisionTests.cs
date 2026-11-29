using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Every owned slot takes only what nothing else holds (ownership-v2 Requirement 6.3 and 6.9, owned-fields
/// Requirements 2.4 and 8), and only an owned binding may take a value out of an owned field.
/// </summary>
[Trait("Tier", "2")]
public sealed class OwnedDestinationDecisionTests
{
    private const string ParameterNotOwned = "parameter 'ext' is not owned, so the caller may still hold its value";

    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    private readonly HandBuiltModel model = new();
    private readonly ClassType unit;
    private readonly ClassType box = Owned("Box");
    private readonly Constructor fresh;
    private readonly ClassType holder = Owned("Holder");
    private readonly List<MistType> declared = [];

    public OwnedDestinationDecisionTests()
    {
        unit = model.Type("Void");
        fresh = new Constructor(box.Name, box, [], Public) { DeclaringType = box, Body = HandBuiltModel.Block() };
        box.ConstructorsList.Add(fresh);
        declared.AddRange([box, holder]);
    }

    [Theory]
    [InlineData(OwnershipKind.Owned, false, true)]
    [InlineData(OwnershipKind.Owned, true, false)]
    [InlineData(OwnershipKind.Borrowed, false, false)]
    public void AChainArgumentIsJudgedByTheParameterItFills(OwnershipKind ownership, bool flattened, bool refused)
    {
        var inner = new Parameter("inner", box, new ParameterModifier(false, false, ownership)) { IsFlattened = flattened };
        var (chaining, argument) = Chain([inner], Ref(Input("ext"), 37));

        var findings = Judge(argument, chaining);

        if(refused)
        {
            AssertRefused(Assert.Single(findings), "owned parameter 'inner'", ParameterNotOwned);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Fact]
    public void AChainArgumentPastTheTargetsParametersFillsNoOwnedSlot()
    {
        var inner = new Parameter("inner", box, new ParameterModifier(false, false, OwnershipKind.Owned));
        var ext = Input("ext");
        var (chaining, first) = Chain([inner], Ref(ext, 37), Ref(ext, 40));
        var extra = chaining.ChainArgumentsList[1];

        AssertRefused(Assert.Single(Judge(first, chaining)), "owned parameter 'inner'", ParameterNotOwned);
        Assert.Empty(Judge(extra, chaining));
    }

    public static TheoryData<string, string> Destinations => new()
    {
        { "initializer-field", "owned field 'Kept'" },
        { "ref-return", "the slot 'At' returns a reference to" },
        { "property", "'h.Prop'" },
        { "initializer-property", "'Prop'" },
    };

    [Theory]
    [MemberData(nameof(Destinations))]
    public void AStoreOutsideAPromisedScopeNamesTheOwnedSlotItFills(string target, string destination)
    {
        var method = Store(target, Public);

        AssertRefused(Assert.Single(Judge(method.Body!, method)), destination, ParameterNotOwned);
    }

    [Theory]
    [InlineData("pure-method")]
    [InlineData("local-method")]
    [InlineData("local-setter")]
    [InlineData("pure-property-getter")]
    public void APromisedScopesStoresAreJudgedAsALambdasStoresAre(string scope)
    {
        var slot = Field(holder, "Kept", box, OwnershipKind.Owned);
        var ext = Input("ext");
        Statement store(int offset)
        {
            return new ExpressionStatement(Assign(new FieldReferenceExpression(HandBuiltModel.Node(), slot), Ref(ext, offset)));
        }

        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(store(40)), false, model.Interner.GetOrCreateFunctionType([], unit, false));
        var body = HandBuiltModel.Block(store(37), new ExpressionStatement(lambda));
        object member = scope switch
        {
            "pure-method" => Method("Keep", Public with { IsPure = true }, body, ext),
            "local-method" => Method("Keep", Public with { IsLocal = true }, body, ext),
            "local-setter" => new Property("Value", box, Public) { DeclaringType = holder, Setter = new PropertyAccessor { Body = body, OwnModifiers = Public with { IsLocal = true } } },
            _ => new Property("Value", box, Public with { IsPure = true }) { DeclaringType = holder, Getter = new PropertyAccessor { Body = body } },
        };

        var found = Judge(body, member);

        Assert.Equal(2, found.Count);
        AssertRefused(found[0], "owned field 'Kept'", ParameterNotOwned);
        AssertRefused(found[1], "owned field 'Kept'", ParameterNotOwned, column: 41);
    }

    [Fact]
    public void ADeconstructionWhoseTargetIsNotAssignableJudgesNoOwnedBinding()
    {
        var ext = Input("ext");
        var first = new LocalVariable("first", box) { Ownership = OwnershipKind.Owned };
        var second = new LocalVariable("second", box) { Ownership = OwnershipKind.Owned };
        var tuple = model.Interner.GetOrCreateTupleType([box, box]);
        var targets = new TupleLiteralExpression(HandBuiltModel.Node(), [Ref(first), Ref(second)], [null, null], tuple);
        var values = new TupleLiteralExpression(HandBuiltModel.Node(), [New(), Ref(ext, 37)], [null, null], tuple);
        var method = Method("Split", Public, HandBuiltModel.Block(
            new LocalDeclarationStatement(first, New()), new LocalDeclarationStatement(second, New()),
            new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), targets, values, tuple))), ext);

        Assert.Empty(Judge(method.Body!, method));
    }

    [Theory]
    [InlineData(false, "Kept")]
    [InlineData(true, "Copy")]
    public void ACastCopyingADerivedCloneNamesTheOperandWhenItCannotBeCopiedAndOtherwiseTheTarget(bool operandCopies, string named)
    {
        var copy = HandBuiltModel.Class("Copy");
        var operandType = operandCopies
            ? new ClassType("Plain", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
            : HandBuiltModel.Class("Kept");
        var conversion = new CastOperator(copy, new Parameter("value", operandType), false, Public with { IsStatic = true }) { DeclaringType = copy, CopiesDerivedClone = true };
        var cast = new CastExpression(HandBuiltModel.Node(37), Ref(new LocalVariable("source", operandType)), copy, [new ConversionFunction(conversion, operandType, copy)], copy);
        var method = Method("Run", Public, HandBuiltModel.Block(new ExpressionStatement(cast)));

        var finding = Assert.Single(Judge(method.Body!, method));

        Assert.Equal("MIST0506", finding.Number.Value);
        Assert.Equal(38, finding.Position().Start.Column);
        Assert.StartsWith($"Cannot clone this '{named}': ", finding.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADefaultEntryReadingAStaticOfAnOwnedTypeIsRefusedAsAnUnownedSource(bool nested)
    {
        var store = HandBuiltModel.Class("Store");
        var shared = Field(store, "Shared", box, OwnershipKind.Unrestricted, isStatic: true);
        declared.Add(store);
        DefaultEntry entry = new DefaultValueEntry("Inner", StaticRead(shared, 37));
        if(nested)
        {
            var part = Owned("Part");
            _ = Field(part, "Inner", box, OwnershipKind.Unrestricted);
            entry = new DefaultBindingEntry(Field(holder, "Part", part, OwnershipKind.Unrestricted).Name, part, [entry], new DefaultTypeBindingDefaultFieldInitializerNode());
        }
        else
        {
            _ = Field(holder, "Inner", box, OwnershipKind.Unrestricted);
        }

        holder.DefaultBlock = new DefaultBlock([entry], new DefaultBlockDeclarationNode());

        Assert.True(DisciplineAnalyzer.StaticOwned(shared, new CloneDerivation([])));
        AssertRefused(Assert.Single(JudgeDefaults(holder)), "owned field 'Inner'", "field 'Shared' is storage other references reach");
    }

    [Fact]
    public void AFieldInitializerReadingAStaticOfAnOwnedTypeIsRefusedAsAnUnownedSource()
    {
        var store = HandBuiltModel.Class("Store");
        var shared = Field(store, "Shared", box, OwnershipKind.Unrestricted, isStatic: true);
        declared.Add(store);
        var inner = Field(holder, "Inner", box, OwnershipKind.Unrestricted);
        inner.Initializer = StaticRead(shared, 37);

        AssertRefused(Assert.Single(Judge(inner.Initializer, inner)), "owned field 'Inner'", "field 'Shared' is storage other references reach");
    }

    private Method Store(string target, MemberModifiers modifiers)
    {
        var kept = Field(holder, "Kept", box, OwnershipKind.Owned);
        var ext = Input("ext");
        Statement statement;
        if(target == "initializer-field")
        {
            var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), kept.Name, Ref(ext, 37), box, member: new FieldResult(kept, holder, []));
            var make = new Constructor(holder.Name, holder, [], Public) { DeclaringType = holder, Body = HandBuiltModel.Block() };
            holder.ConstructorsList.Add(make);
            statement = new ExpressionStatement(new NewExpression(HandBuiltModel.Node(), holder, [], make, [entry], []));
        }
        else if(target.EndsWith("property", StringComparison.Ordinal))
        {
            var prop = new Property("Prop", box, Public) { DeclaringType = holder };
            holder.PropertiesList.Add(prop);
            var found = new PropertyResult(prop, holder, []);
            var make = new Constructor(holder.Name, holder, [], Public) { DeclaringType = holder, Body = HandBuiltModel.Block() };
            holder.ConstructorsList.Add(make);
            var stored = target == "property"
                ? (Expression)Assign(new MemberAccessExpression(HandBuiltModel.Node(), Ref(new LocalVariable("h", holder)), prop.Name, box, member: found), Ref(ext, 37))
                : new NewExpression(HandBuiltModel.Node(), holder, [], make, [new ObjectInitializerAssignment(HandBuiltModel.Node(), prop.Name, Ref(ext, 37), box, member: found)], []);
            statement = new ExpressionStatement(stored);
        }
        else
        {
            statement = new ExpressionStatement(Assign(Call(Method("At", Public with { IsRef = true }, null)), Ref(ext, 37)));
        }

        return Method("Take", modifiers, HandBuiltModel.Block(statement), ext);
    }

    private static ClassType Owned(string name)
    {
        var type = HandBuiltModel.Class(name);
        type.Modifiers = new MemberModifiers { IsOwned = true };
        return type;
    }

    private (Constructor Chaining, Expression First) Chain(List<Parameter> targetParameters, params Expression[] arguments)
    {
        var target = new Constructor(holder.Name, holder, targetParameters, Public) { DeclaringType = holder, Body = HandBuiltModel.Block() };
        var chaining = new Constructor(holder.Name, holder, [Input("ext").Parameter!], Public) { DeclaringType = holder, Body = HandBuiltModel.Block(), ChainedConstructor = target };
        chaining.ChainArgumentsList.AddRange(arguments);
        holder.ConstructorsList.AddRange([target, chaining]);
        return (chaining, arguments[0]);
    }

    private Method Method(string name, MemberModifiers modifiers, Block? body, params LocalVariable[] inputs)
    {
        var method = new Method(name, body is null ? box : unit, [.. inputs.Select(input => input.Parameter!)], modifiers) { DeclaringType = holder, Body = body };
        holder.MethodsList.Add(method);
        return method;
    }

    private IReadOnlyList<Diagnostic> Judge(object root, object member)
    {
        var diagnostics = new DiagnosticBag();
        var context = model.Context(new OwnershipAnalyzer(), diagnostics, root, declared, holder, member);
        OwnedDestinations.Judge(context, context.Bodies.Single());
        return diagnostics.ToImmutableArray();
    }

    private IReadOnlyList<Diagnostic> JudgeDefaults(ConcreteType type)
    {
        var diagnostics = new DiagnosticBag();
        OwnedDestinations.JudgeDefaults(model.Context(new OwnershipAnalyzer(), diagnostics, types: declared), type);
        return diagnostics.ToImmutableArray();
    }

    private static MemberAccessExpression StaticRead(Field field, int offset)
    {
        var owner = field.DeclaringType!;
        return new MemberAccessExpression(HandBuiltModel.Node(offset), new TypeReferenceExpression(HandBuiltModel.Node(), owner), field.Name, field.Type,
            member: new FieldResult(field, owner, []));
    }

    private static void AssertRefused(Diagnostic finding, string destination, string reason, int column = 38)
    {
        Assert.Equal("MIST0264", finding.Number.Value);
        Assert.Equal(column, finding.Position().Start.Column);
        Assert.StartsWith($"Cannot move this value into {destination}: {reason}. An owned destination", finding.Message, StringComparison.Ordinal);
    }

    private static Field Field(ConcreteType owner, string name, IMistType type, OwnershipKind ownership, bool isStatic = false)
    {
        var field = new Field(name, type, ownership, Public with { IsStatic = isStatic, IsReadonly = isStatic }) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        return field;
    }

    private LocalVariable Input(string name)
    {
        return new LocalVariable(name, box) { Ownership = OwnershipKind.Borrowed, Parameter = new Parameter(name, box, new ParameterModifier(false, false, OwnershipKind.Borrowed)) };
    }

    private NewExpression New()
    {
        return new NewExpression(HandBuiltModel.Node(), box, [], fresh, [], []);
    }

    private static LocalReferenceExpression Ref(LocalVariable local, int offset = 0)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(offset), local);
    }

    private static AssignmentExpression Assign(Expression target, Expression value)
    {
        return new AssignmentExpression(HandBuiltModel.Node(), target, value, target.Type);
    }

    private static InvocationExpression Call(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}