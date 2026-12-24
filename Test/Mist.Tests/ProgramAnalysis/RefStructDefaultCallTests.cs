using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RefStructDefaultCallTests
{
    private readonly DeclarationFragments fragment = new();
    private readonly AbstractType contract;

    public RefStructDefaultCallTests()
    {
        contract = fragment.Abstract("IDef");
    }

    private MistType Integer => fragment.Built.Type("Int32");

    private ThisExpression This => new(HandBuiltModel.Node(), contract);

    [Theory]
    [InlineData("stored", true, true)]
    [InlineData("stored", false, false)]
    [InlineData("type test that binds", true, true)]
    [InlineData("type test", true, false)]
    [InlineData("receiver", true, false)]
    public void ACallOfADefaultOnARefStruct_IsRefusedWhereTheDefaultUsesThisAsTheAbstract(string use, bool isRef, bool refused)
    {
        var called = Default("D", Using(use));
        var type = Structure(isRef);

        AssertCall(called, type, refused);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ADefaultCallingSuchADefaultOnThis_IsRefusedUnlessTheRefStructAnswersThatOne(bool answered, bool refused)
    {
        var called = Default("D", Calling(Default("Inner", Using("stored"))));
        var type = Structure(isRef: true);
        if(answered)
        {
            _ = DeclarationFragments.Method(type, "Inner", Integer);
        }

        AssertCall(called, type, refused);
    }

    [Theory]
    [InlineData("none", true)]
    [InlineData("own", false)]
    [InlineData("private", false)]
    [InlineData("inherited", false)]
    [InlineData("static", true)]
    [InlineData("parameter", true)]
    [InlineData("listed default", false)]
    [InlineData("listed default that boxes", true)]
    [InlineData("two listed defaults", true)]
    public void ADefaultHashingThis_IsRefusedUnlessTheRefStructHasTheMemberTheCallRuns(string member, bool refused)
    {
        var called = Default("D", Extending("GetHashCode"));
        var type = Structure(isRef: true);
        Hash(type, member);

        AssertCall(called, type, refused);
    }

    [Theory]
    [InlineData("Int32", "Int32", false)]
    [InlineData("Int32", "Int64", false)]
    [InlineData("Int32", "Byte", false)]
    [InlineData("Int32", "String", true)]
    public void ADefaultComparingThis_IsRefusedUnlessTheRefStructsEqualsTakesTheArgument(string given, string taken, bool refused)
    {
        var called = Default("D", Extending("Equals", HandBuiltModel.Literal(fragment.Built.Type(given), 3)));
        var type = Structure(isRef: true);
        _ = DeclarationFragments.Method(type, "Equals", fragment.Built.Type("Boolean"), fragment.Built.Type(taken));

        AssertCall(called, type, refused);
    }

    [Theory]
    [InlineData("ToString")]
    [InlineData("GetType")]
    [InlineData("Extended")]
    public void ADefaultCallingAnotherExtensionOnThis_IsRefusedBesideAMemberOfThatNameToo(string name)
    {
        var called = Default("D", Extending(name));
        var type = Structure(isRef: true);
        _ = DeclarationFragments.Method(type, name, Integer);

        AssertCall(called, type, refused: true);
    }

    [Theory]
    [InlineData("ToString", "none", true, true)]
    [InlineData("ToString", "own", true, false)]
    [InlineData("ToString", "inherited", true, false)]
    [InlineData("ToString", "of .NET", true, false)]
    [InlineData("GetHashCode", "none", true, true)]
    [InlineData("GetHashCode", "own", true, false)]
    [InlineData("ToString", "none", false, false)]
    public void AnObjectMemberCalledOnARefStruct_IsRefusedUnlessTheRefStructHasIt(string name, string member, bool isRef, bool refused)
    {
        var type = Structure(isRef);
        if(member == "own")
        {
            _ = DeclarationFragments.Method(type, name, Integer);
        }
        else if(member == "inherited")
        {
            type.BaseType = Structure(isRef: false);
            _ = DeclarationFragments.Method((StructType)type.BaseType, name, Integer);
        }
        else if(member == "of .NET")
        {
            type.Modifiers = type.Modifiers with { IsIntrinsic = true };
        }

        Assert.Equal(refused ? ["MIST0250"] : [], Reported(name, type, new Method(name, Integer, [], DeclarationFragments.Public)
        {
            DeclaringBlock = new ExtensionBlock("self", "Standard", new Scope(null), null) { ResolvedReceiverType = UnknownType.Instance },
        }));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AClassMemberCalledOnARefStruct_IsRefusedUnlessTheRefStructHasOneOfItsShape(bool answered, bool refused)
    {
        var type = Structure(isRef: true);
        if(answered)
        {
            _ = DeclarationFragments.Method(type, "ToString", Integer);
        }

        Assert.Equal(refused ? ["MIST0250"] : [], Reported("ToString", type,
            new Method("ToString", Integer, [], DeclarationFragments.Public) { DeclaringType = HandBuiltModel.Class("ValueType") }));
    }

    private IEnumerable<string> Reported(string name, StructType type, Method called)
    {
        var node = HandBuiltModel.Node(37);
        var call = new InvocationExpression(node, new MemberAccessExpression(node, HandBuiltModel.Literal(type), name, Integer), [], Integer, called, []);

        return fragment.Built.Analyze(new RefStructPositionAnalyzer(), new ExpressionStatement(call)).Select(diagnostic => diagnostic.Number.Value);
    }

    [Theory]
    [InlineData("own", true)]
    [InlineData("none", false)]
    public void ABaseBodyCallingADefaultThatHashesThis_KeepsItsCopyWhereTheRefStructHasTheMember(string member, bool kept)
    {
        var called = Default("D", Extending("GetHashCode"));
        var type = Structure(isRef: true);
        type.BaseAbstractTypes.Clear();
        var root = Structure(isRef: false);
        type.BaseType = root;
        root.MethodsList.Add(new Method("Go", Integer, [], DeclarationFragments.Public) { DeclaringType = root, Body = Calling(called) });
        Hash(type, member);

        Assert.Equal(kept, DefaultMemberDuplication.For(type, type.MethodsList).Exists(entry => ReferenceEquals(entry.Method, called) && entry.GeneratedName is not null));
    }

    [Fact]
    public void ACallOfADefaultWhoseSlotAWithBlockMaps_IsRefusedToo()
    {
        var called = Default("D", Using("stored"));
        var root = Structure(isRef: false);
        var type = Structure(isRef: true);
        type.BaseAbstractTypes.Clear();
        type.BaseType = root;
        type.ConformancesList.Add(new ConformanceDeclaration(type, contract, "Filling",
            [new MethodMapping(DeclarationFragments.Method(type, "Z", Integer), called, contract)], [], HandBuiltModel.Node(70)));

        AssertCall(called, type, refused: true);
    }

    [Fact]
    public void ARefStructTakingSuchADefault_IsAdmittedAndAnswersItWithoutItsBody()
    {
        _ = Default("D", Using("stored"));
        var type = Structure(isRef: true);

        var answer = Assert.Single(DefaultMemberDuplication.For(type, type.MethodsList));

        Assert.True(answer is { Explicit: true, Unreached: true });
        Assert.Empty(fragment.Run(new RefStructPositionAnalyzer()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMappingNamingSuchADefault_IsAnsweredWithoutIt(bool mappedAway)
    {
        var called = Default("D", Using("stored"));
        var type = Structure(isRef: true);
        if(mappedAway)
        {
            type.BaseAbstractTypes.Clear();
            type.BaseType = Structure(isRef: false);
            type.ConformancesList.Add(new ConformanceDeclaration(type, contract, "Filling",
                [new MethodMapping(DeclarationFragments.Method(type, "Z", Integer), called, contract)], [], HandBuiltModel.Node(60)));
        }

        var target = fragment.Abstract("ITarget");
        type.ConformancesList.Add(new ConformanceDeclaration(type, target, "Filling",
            [new MethodMapping(called, DeclarationFragments.Method(target, "E", Integer), target)], [], HandBuiltModel.Node(70)));
        var writer = new CSharpWriter();

        TypeEmitter.EmitTypeBody(type, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, new DiagnosticBag());

        Assert.Contains("ITarget.E() => throw new", writer.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(DefaultMemberDuplication.For(type, type.MethodsList), entry => entry.GeneratedName is not null);
    }

    private void AssertCall(Method called, StructType type, bool refused)
    {
        var node = HandBuiltModel.Node(37);
        var call = new InvocationExpression(node, new MemberAccessExpression(node, HandBuiltModel.Literal(type), "D", Integer), [], Integer, called, []);

        var diagnostics = fragment.Built.Analyze(new RefStructPositionAnalyzer(), new ExpressionStatement(call));

        Assert.Equal(refused ? ["MIST0250"] : [], diagnostics.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(diagnostics, diagnostic => Assert.Contains("cannot be converted to 'IDef'", diagnostic.Message, StringComparison.Ordinal));
    }

    private void Hash(StructType type, string member)
    {
        switch(member)
        {
            case "own":
                _ = DeclarationFragments.Method(type, "GetHashCode", Integer);
                break;

            case "private":
                type.MethodsList.Add(new Method("GetHashCode", Integer, [], new MemberModifiers { Accessibility = Accessibility.Private }) { DeclaringType = type });
                break;

            case "inherited":
                var root = Structure(isRef: false);
                type.BaseType = root;
                _ = DeclarationFragments.Method(root, "GetHashCode", Integer);
                break;

            case "static":
                type.MethodsList.Add(new Method("GetHashCode", Integer, [], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = type });
                break;

            case "parameter":
                _ = DeclarationFragments.Method(type, "GetHashCode", Integer, Integer);
                break;

            case "listed default":
                List(type, "IHash", HandBuiltModel.Block());
                break;

            case "listed default that boxes":
                List(type, "IHash", Using("stored"));
                break;

            case "two listed defaults":
                List(type, "IHash", HandBuiltModel.Block());
                List(type, "IOther", HandBuiltModel.Block());
                break;
        }
    }

    private void List(StructType type, string name, Block body)
    {
        var listed = fragment.Abstract(name);
        _ = Default("GetHashCode", body, listed);
        type.BaseAbstractTypes.Add(listed);
    }

    private Block Extending(string name, params Expression[] arguments)
    {
        var node = HandBuiltModel.Node();
        var extension = new Method(name, Integer, [.. arguments.Select((argument, i) => new Parameter($"p{i}", argument.Type))], DeclarationFragments.Public)
        {
            DeclaringBlock = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = contract },
        };
        return HandBuiltModel.Block(LifetimeFragments.Run(
            new InvocationExpression(node, new MemberAccessExpression(node, This, name, Integer), arguments, Integer, extension, [])));
    }

    private Method Default(string name, Block body, AbstractType? owner = null)
    {
        owner ??= contract;
        var method = new Method(name, Integer, [], DeclarationFragments.Public)
        {
            DeclarationNode = HandBuiltModel.Node(25),
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope),
            Body = body,
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private Block Using(string use)
    {
        var tested = new TypeTestPattern(HandBuiltModel.Node(), contract, use == "type test" ? null : new LocalVariable("t", contract));

        return use switch
        {
            "stored" => HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("self", contract), This)),
            "receiver" => HandBuiltModel.Block(LifetimeFragments.Run(new MemberAccessExpression(HandBuiltModel.Node(), This, "D", Integer))),
            _ => HandBuiltModel.Block(LifetimeFragments.Run(new IsPatternExpression(HandBuiltModel.Node(), This, tested, fragment.Built.Type("Boolean")))),
        };
    }

    private Block Calling(Method inner)
    {
        var node = HandBuiltModel.Node();
        return HandBuiltModel.Block(LifetimeFragments.Run(new InvocationExpression(node, new MethodReferenceExpression(node, inner), [], Integer, inner, [])));
    }

    private StructType Structure(bool isRef)
    {
        var type = new StructType("Leaf", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsRef = isRef },
        };
        type.BaseAbstractTypes.Add(contract);
        fragment.Types.Add(type);
        return type;
    }
}