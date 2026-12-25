using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class AsyncSlotBridgeEmissionTests
{
    private readonly HandBuiltModel built = new();
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);

    [Theory]
    [InlineData(false, "int Probe.IReader.Read() => this.Read().GetAwaiter().GetResult();")]
    [InlineData(true, "void Probe.IReader.Read() => this.Read().GetAwaiter().GetResult();")]
    public void ASlotCompletesItsPromotedImplementationWithoutChangingItsReturnType(bool unit, string expected)
    {
        var result = built.Type(unit ? "Void" : "Int32");
        var contract = Contract();
        _ = Member(contract, "Read", result);
        var reader = Reader(contract);
        var source = Member(reader, "Read", result);
        built.Model.TaskDrops.RecordDrop(source);

        Assert.Equal(expected, EmitBridge(reader));
        Assert.Same(result, source.ReturnType);
    }

    [Theory]
    [InlineData(true, "void Probe.IEnds.Drop() => this.Drop().GetAwaiter().GetResult();")]
    [InlineData(false, "")]
    public void ASynthesizedDropCompletesForItsSlotWhereItsHierarchyDropsAsynchronously(bool suspends, string expected)
    {
        var f = new LifetimeFragments();
        var contract = Contract("IEnds");
        _ = Member(contract, "Drop", f.Void);
        var fragment = new DeclarationFragments();
        var parent = fragment.Class("Parent");
        parent.BaseAbstractTypes.Add(contract);
        parent.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        parent.FieldsList.Add(new Field("held", f.Token, OwnershipKind.Unrestricted, default) { DeclaringType = parent });
        var child = fragment.Class("Child");
        child.BaseType = parent;
        child.Modifiers = parent.Modifiers;
        var drop = Member(child, "Drop", f.Void);
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.AddRange([parent, child]);
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        _ = f.Model.Model.RegisterType(((ConstructedType)f.Task).Definition);
        if(suspends)
        {
            f.Model.Model.TaskDrops.RecordDrop(drop);
        }

        var writer = new CSharpWriter();
        var any = false;
        using(AsyncPromotion.Enter(f.Model.Model))
        {
            AsyncSlotBridgeEmitter.Emit(parent, writer, new DiagnosticBag(), ref any);
        }

        Assert.Equal(expected, writer.ToString().Trim());
    }

    [Fact]
    public void AGenericInheritedSlotUsesItsClosedDeclaringInterfaceAndInheritedImplementation()
    {
        var contract = Contract("IReader<>");
        var parameter = new TypeParameter("T", 0, contract.Scope, contract);
        contract.TypeParametersList.Add(parameter);
        _ = Member(contract, "Read", parameter);
        var inheritedContract = Contract("IChild");
        inheritedContract.BaseAbstractTypes.Add(new ConstructedType(contract, [built.Type("Int32")]));
        var baseReader = HandBuiltModel.Class("BaseReader<>");
        var baseParameter = new TypeParameter("U", 0, baseReader.Scope, baseReader);
        baseReader.TypeParametersList.Add(baseParameter);
        var source = Member(baseReader, "Read", baseParameter);
        var reader = Reader(inheritedContract);
        reader.BaseType = new ConstructedType(baseReader, [built.Type("Int32")]);
        built.Model.TaskDrops.RecordDrop(source);

        Assert.Equal("int Probe.IReader<int>.Read() => this.Read().GetAwaiter().GetResult();", EmitBridge(reader));
    }

    [Fact]
    public void AGenericMethodSlotPassesItsOwnTypeArgumentsAndRefParameters()
    {
        var contract = Contract();
        var parameter = new TypeParameter("T", 0, new Scope(contract.Scope), declaringType: null);
        var slot = Member(contract, "Read", parameter);
        slot.TypeParametersList.Add(parameter);
        slot.ParametersList.Add(new Parameter("value", parameter, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref)));
        var reader = Reader(contract);
        var sourceParameter = new TypeParameter("U", 0, new Scope(reader.Scope), declaringType: null);
        var source = Member(reader, "Read", sourceParameter);
        source.TypeParametersList.Add(sourceParameter);
        source.ParametersList.Add(new Parameter("value", sourceParameter, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref)));
        built.Model.TaskDrops.RecordDrop(source);

        Assert.Equal("T Probe.IReader.Read<T>(ref T value) => this.Read<T>(ref value).GetAwaiter().GetResult();", EmitBridge(reader));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OrdinarySyncAndDeclaredAsyncSlotsNeedNoPromotionBridge(bool declaredAsync)
    {
        var result = built.Type("Int32");
        var contract = Contract();
        _ = Member(contract, "Read", result, declaredAsync);
        var reader = Reader(contract);
        _ = Member(reader, "Read", result, declaredAsync);

        Assert.Empty(EmitBridge(reader));
    }

    [Fact]
    public void ASlotAnsweredByAQualifiedMemberIsNotCompletedFromThePromotedPublicOne()
    {
        var contract = Contract();
        _ = Member(contract, "Read", built.Type("Int32"));
        var reader = Reader(contract);
        built.Model.TaskDrops.RecordDrop(Member(reader, "Read", built.Type("Int32")));
        reader.MethodsList.Add(new Method("Read", built.Type("Int32"), [], Public) { DeclaringType = reader, ImplementedClosing = contract });

        Assert.Empty(EmitBridge(reader));
    }

    [Fact]
    public void AnOverloadWithADifferentSignatureCannotFillTheSlot()
    {
        var contract = Contract();
        _ = Member(contract, "Read", built.Type("Int32"));
        var reader = Reader(contract);
        var unrelated = Member(reader, "Read", built.Type("String"));
        built.Model.TaskDrops.RecordDrop(unrelated);

        Assert.Empty(EmitBridge(reader));
    }

    [Theory]
    [InlineData(false, "int Probe.IReader.Read() => this.Fetch().GetAwaiter().GetResult();")]
    [InlineData(true, "int Probe.IReader<int>.Read() => this.Read().GetAwaiter().GetResult();")]
    public void ARetroactiveMappingCompletesTheSelectedSourceExactlyOnce(bool closedGeneric, string expected)
    {
        var contract = Contract(closedGeneric ? "IReader<>" : "IReader");
        var parameter = new TypeParameter("T", 0, contract.Scope, contract);
        var slot = Member(contract, "Read", closedGeneric ? parameter : built.Type("Int32"));
        if(closedGeneric)
        {
            contract.TypeParametersList.Add(parameter);
        }

        var target = closedGeneric
            ? new Method("Read", built.Type("Int32"), [], Public) { DeclaringType = contract }
            : slot;
        IMistType declarer = closedGeneric ? new ConstructedType(contract, [built.Type("Int32")]) : contract;
        var reader = HandBuiltModel.Class("Reader");
        var source = Member(reader, closedGeneric ? "Read" : "Fetch", built.Type("Int32"));
        reader.ConformancesList.Add(new ConformanceDeclaration(reader, declarer, "Probe", [new MethodMapping(source, target, declarer)], [], HandBuiltModel.Node()));
        built.Model.TaskDrops.RecordDrop(source);
        var writer = new CSharpWriter();
        var any = false;

        using(AsyncPromotion.Enter(built.Model))
        {
            ConformanceEmitter.Emit(reader, writer, new DiagnosticBag(), ref any);
            AsyncSlotBridgeEmitter.Emit(reader, writer, new DiagnosticBag(), ref any);
        }

        Assert.Equal(expected, writer.ToString().Trim());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADefaultAndItsRestatementCompleteTaskCallsWithinTheirDeclaredSlot(bool declaredAsync)
    {
        var integer = built.Type("Int32");
        var task = new ClassType("Task<>", "Standard", new Scope(null), null, null);
        _ = built.Model.RegisterType(task);
        var taskInteger = new ConstructedType(task, [integer]);
        var fetch = new Method("Fetch", taskInteger, [], Public with { IsAsync = true });
        var invocation = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), fetch), [], taskInteger, fetch, []);
        var drop = new Method("Drop", integer, [], Public with { IsIntrinsic = true }) { DeclaringType = task };
        var awaited = new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), invocation, "Drop", integer), [], integer, drop, []);
        var contract = Contract();
        var method = new Method("Read", declaredAsync ? taskInteger : integer, [], Public with { IsAsync = declaredAsync })
        {
            DeclaringType = contract,
            Body = HandBuiltModel.Block(new ReturnStatement(awaited, integer)),
        };
        contract.MethodsList.Add(method);
        built.Model.TaskDrops.RecordDrop(method);
        var writer = new CSharpWriter();

        using(AsyncPromotion.Enter(built.Model))
        {
            TypeEmitter.EmitInterfaceMethod(method, writer, new DiagnosticBag());
            TypeEmitter.EmitRestatedDefault(method, writer, new DiagnosticBag());
        }

        var emitted = writer.ToString();
        if(declaredAsync)
        {
            Assert.Contains("async System.Threading.Tasks.Task<int> Read()", emitted, StringComparison.Ordinal);
            Assert.Contains("public async System.Threading.Tasks.Task<int> Read()", emitted, StringComparison.Ordinal);
            Assert.Equal(2, emitted.Split("await Fetch()", StringSplitOptions.None).Length - 1);
            Assert.DoesNotContain("GetAwaiter", emitted, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains("int Read()", emitted, StringComparison.Ordinal);
            Assert.Contains("public int Read()", emitted, StringComparison.Ordinal);
            Assert.Equal(2, emitted.Split("Fetch().GetAwaiter().GetResult()", StringSplitOptions.None).Length - 1);
            Assert.DoesNotContain("await ", emitted, StringComparison.Ordinal);
            Assert.DoesNotContain("Task<int> Read", emitted, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void APlainMemberIsNotBridgedToTheClosingAQualifiedMemberAnswers()
    {
        var integer = built.Type("Int32");
        var contract = Contract("IMaker<>");
        contract.TypeParametersList.Add(new TypeParameter("T", 0, contract.Scope, contract));
        _ = Member(contract, "Make", integer);
        var qualifiedClosing = new ConstructedType(contract, [built.Type("String")]);
        var maker = HandBuiltModel.Class("Maker");
        maker.BaseAbstractTypes.AddRange([new ConstructedType(contract, [integer]), qualifiedClosing]);
        maker.MethodsList.Add(new Method("Make", integer, [], new MemberModifiers { Accessibility = Accessibility.Private })
        {
            DeclaringType = maker,
            ImplementedClosing = qualifiedClosing,
        });
        built.Model.TaskDrops.RecordDrop(Member(maker, "Make", integer));

        Assert.Equal("int Probe.IMaker<int>.Make() => this.Make().GetAwaiter().GetResult();", EmitBridge(maker));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APromotedQualifiedMember_IsCompletedForItsSlotAndForCallsByName(bool isStruct)
    {
        var integer = built.Type("Int32");
        _ = built.Model.RegisterType(new ClassType("Task<>", "Standard", new Scope(null), null, null));
        var contract = Contract();
        var slot = Member(contract, "Read", integer);
        slot.ParametersList.Add(new Parameter("at", integer));
        ConcreteType reader = isStruct ? HandBuiltModel.Struct("Reader") : HandBuiltModel.Class("Reader");
        reader.BaseAbstractTypes.Add(contract);
        var source = new Method("Read", integer, [new Parameter("index", integer)], new MemberModifiers { Accessibility = Accessibility.Private })
        {
            DeclaringType = reader,
            ImplementedClosing = contract,
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(integer, 1L), integer)),
        };
        reader.MethodsList.Add(source);
        built.Model.TaskDrops.RecordDrop(source);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        using(AsyncPromotion.Enter(built.Model))
        {
            MethodEmitter.Emit(source, emitReadonly: false, writer, diagnostics, owner: reader);

            Assert.Equal(QualifiedCall.CompletedName(source), QualifiedCall.Name(reader, slot));
        }

        Assert.Empty(diagnostics.ToImmutableArray());
        var emitted = writer.ToString();
        Assert.Contains("async System.Threading.Tasks.Task<int> __Read_Reader0(int index)", emitted, StringComparison.Ordinal);
        Assert.Contains(
            "public int __Read_Reader0ǀCompleted(int index) => this.__Read_Reader0(index).GetAwaiter().GetResult();", emitted, StringComparison.Ordinal);
        Assert.Contains("int Probe.IReader.Read(int at) => this.__Read_Reader0(at).GetAwaiter().GetResult();", emitted, StringComparison.Ordinal);
    }

    private string EmitBridge(ClassType reader)
    {
        var writer = new CSharpWriter();
        var any = false;
        using(AsyncPromotion.Enter(built.Model))
        {
            AsyncSlotBridgeEmitter.Emit(reader, writer, new DiagnosticBag(), ref any);
        }

        return writer.ToString().Trim();
    }

    private static AbstractType Contract(string name = "IReader")
    {
        return new AbstractType(name, "Probe", new Scope(null), null, null) { Assembly = Source };
    }

    private static ClassType Reader(AbstractType contract)
    {
        var reader = HandBuiltModel.Class("Reader");
        reader.BaseAbstractTypes.Add(contract);
        return reader;
    }

    private static Method Member(MemberType owner, string name, IMistType result, bool declaredAsync = false)
    {
        var method = new Method(name, result, [], Public with { IsAsync = declaredAsync }) { DeclaringType = owner };
        owner.MethodsList.Add(method);
        return method;
    }
}