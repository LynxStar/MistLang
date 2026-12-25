using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class AsyncConstructionTests
{
    [Fact]
    [Trait("Tier", "2")]
    public void AChainedFactoryForwardsTheLendersCellToTheBase()
    {
        var type = HandBuiltModel.OwnedStruct("Gauge");
        var parent = HandBuiltModel.Class("Base");
        var owner = HandBuiltModel.Class("Derived", parent);
        var parameter = LifetimeFragments.Owned("p", type, OwnershipKind.Borrowed);
        var constructor = Constructor(owner, ConstructorChainKind.Base);
        constructor.ParametersList[0] = parameter;
        constructor.ChainedConstructor = Constructor(parent);
        constructor.ChainedConstructor.ParametersList[0] = LifetimeFragments.Owned("item", type, OwnershipKind.Borrowed);
        constructor.ChainArgumentsList.Add(LifetimeFragments.Ref(parameter));
        var source = new LocalVariable("source", type) { Ownership = OwnershipKind.Owned };
        var argument = LifetimeFragments.Ref(source);
        var creation = new NewExpression(HandBuiltModel.Node(), owner, [argument], constructor, [], [type]);
        var fresh = new NewExpression(argument.Node, type, [], null, [], []);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(source, fresh), CloneFragments.Return(creation));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        ConstructorEmitter.Emit(constructor, owner, writer, diagnostics);
        BodyEmitter.EmitBlock(body, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var code = writer.ToString();
        Assert.Contains("__Create_Derived_0(MistAsyncLoan<Gauge> p)", code);
        Assert.Contains("__Initialize_Derived_0(MistAsyncLoan<Gauge> p)", code);
        Assert.Contains("await base.__Initialize_Base_0(new MistAsyncLoan<Gauge>((() => ref p.Value)))", code);
        Assert.Contains("source.Value = new Gauge();", code);
        Assert.Contains("Derived.__Create_Derived_0(new MistAsyncLoan<Gauge>((() => ref source.Value)))", code);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlySuspendingConstructionUsesAFactory(bool asynchronous)
    {
        var owner = HandBuiltModel.Class("Reader");
        var ctor = new Constructor("Reader", owner, [], new MemberModifiers { IsAsync = asynchronous });

        Assert.Equal(asynchronous, AsyncConstruction.Applies(ctor));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void FactoryCompletesInitializationOfTheReturnedInstance(bool valueType)
    {
        var owner = valueType ? (ConcreteType)HandBuiltModel.Struct("Meter") : HandBuiltModel.Class("Reader");
        var constructor = Constructor(owner);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        ConstructorEmitter.Emit(constructor, owner, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var code = writer.ToString();
        Assert.Contains($"__Create_{owner.Name}_0(int n)", code);
        Assert.Contains(valueType ? "return this;" : "return @this;", code);
        Assert.Contains(valueType ? ").__Initialize_Meter_0(n)" : "await @this.__Initialize_Reader_0(n)", code);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void DerivedInitializationAwaitsTheBaseOnTheSameReceiver()
    {
        var parent = HandBuiltModel.Class("Base");
        var owner = HandBuiltModel.Class("Derived", parent);
        var constructor = Constructor(owner, ConstructorChainKind.Base);
        constructor.ChainedConstructor = Constructor(parent);
        constructor.ChainArgumentsList.Add(HandBuiltModel.Literal(new HandBuiltModel().Type("Int32"), 4));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        ConstructorEmitter.Emit(constructor, owner, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("await base.__Initialize_Base_0(4);", writer.ToString());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("static", "static or parameterless")]
    [InlineData("parameterless", "static or parameterless")]
    [InlineData("library", "externally callable")]
    [InlineData("by-reference", "stack-bound storage")]
    [InlineData("readonly field", "constructor-only storage")]
    [InlineData("witness", "hidden witnesses")]
    [InlineData("synchronous base", "synchronous initialization")]
    [InlineData("suspending struct base", "synchronous initialization")]
    [InlineData("chain argument", "a constructor chain with a computed argument or a parameter passed by location")]
    [InlineData("arithmetic", "a constructor chain with a computed argument or a parameter passed by location")]
    public void UnsupportedConstructionReportsAtTheDeclaration(string form, string reason)
    {
        var f = new LifetimeFragments();
        var ancestor = HandBuiltModel.Struct("Meter");
        ConcreteType owner = form == "suspending struct base" ? HandBuiltModel.Struct("Derived") : HandBuiltModel.Class("Reader");
        var chains = form is "synchronous base" or "suspending struct base" or "chain argument" or "arithmetic";
        if(chains)
        {
            owner.BaseType = owner is StructType ? ancestor : HandBuiltModel.Class("Base");
        }

        var parameter = new Parameter("n", f.Int32, new ParameterModifier { IsRef = form == "by-reference" });
        var constructor = new Constructor(owner.Name, owner, form == "parameterless" ? [] : [parameter],
            new MemberModifiers { IsAsync = true, IsStatic = form == "static", Accessibility = Accessibility.Public })
        {
            Body = HandBuiltModel.Block(),
            DeclarationNode = HandBuiltModel.Node(17),
            DeclaringType = owner,
            ChainKind = chains ? ConstructorChainKind.Base : ConstructorChainKind.None,
        };
        switch(form)
        {
            case "library":
                owner.Assembly = new MistAssembly("Library", MistAssemblyKind.Self) { IsLibrary = true };
                break;
            case "readonly field":
                owner.FieldsList.Add(new Field("Value", f.Int32, default, new MemberModifiers { IsReadonly = true }));
                break;
            case "witness":
                constructor.ContextBindingsList.Add(new ContextBinding(f.Int32, "value"));
                break;
            case "arithmetic":
            case "chain argument":
            case "suspending struct base":
                constructor.ChainedConstructor = Constructor((ConcreteType)owner.BaseType!);
                var literal = HandBuiltModel.Literal(f.Int32, 4);
                constructor.ChainArgumentsList.Add(form switch
                {
                    "chain argument" => f.Call(f.Risky),
                    "arithmetic" => new BinaryExpression(literal.Node, LifetimeFragments.Ref(parameter), BinaryOperatorKind.Add, literal, f.Int32),
                    _ => literal,
                });
                break;
        }

        var diagnostics = new DiagnosticBag();
        ConstructorEmitter.Emit(constructor, owner, new CSharpWriter(), diagnostics);

        var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(BackendDiagnostics.AsyncMemberPosition.Number, diagnostic.Number);
        Assert.Contains(reason, diagnostic.Message);
        Assert.Equal(17, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void FlattenedAncestorKeepsOnlySynchronousInitializerOverloads()
    {
        var owner = HandBuiltModel.Struct("Meter");
        var type = new HandBuiltModel().Type("Int32");
        var sync = new Constructor("Meter", owner, [new Parameter("n", type)], default) { Body = HandBuiltModel.Block() };
        var asyncOverload = Constructor(owner);
        asyncOverload.ParametersList.Add(new Parameter("m", type));
        owner.ConstructorsList.AddRange([sync, asyncOverload]);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var emitted = false;

        StructInitEmitter.EmitFor(new AbsorbedAncestor(owner, owner), new Dictionary<StructType, string> { [owner] = "__Meter_ctor" },
            writer, diagnostics, ref emitted);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("__Meter_ctor(int n)", writer.ToString());
        Assert.DoesNotContain("int m", writer.ToString());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnAwaitInsideASynchronousDelegateDoesNotChangeItsEnclosingConstructor()
    {
        var f = new LifetimeFragments();
        var owner = HandBuiltModel.Class("Reader");
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], LifetimeFragments.Drop(new LocalVariable("pending", f.Task)), null, false, new FunctionType([], f.Int32));
        var constructor = new Constructor(owner.Name, owner, [], default) { DeclaringType = owner, Body = HandBuiltModel.Block(LifetimeFragments.Run(lambda)) };
        owner.ConstructorsList.Add(constructor);
        var unit = new CompilationUnit { SourcePath = "reader.mist" };
        unit.Types.Add(owner);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        f.Model.Model.TaskDrops.RecordDrop(constructor);

        using var promotion = AsyncPromotion.Enter(f.Model.Model);

        Assert.False(AsyncConstruction.Applies(constructor));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ReceiverIndependentReadonlyAssignmentCommitsTheAwaitedValueInANativeConstructor()
    {
        var f = new LifetimeFragments();
        f.Int32.Modifiers = new MemberModifiers { IsIntrinsic = true };
        var owner = HandBuiltModel.Class("Reader");
        var field = new Field("Seen", f.Int32, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = true }) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        var target = new FieldReferenceExpression(HandBuiltModel.Node(), field);
        var ctor = new Constructor("Reader", owner, [new Parameter("n", f.Int32)], default)
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(LifetimeFragments.Run(new AssignmentExpression(target.Node, target, f.Call(f.Risky), f.Int32))),
        };
        owner.ConstructorsList.Add(ctor);
        var unit = new CompilationUnit { SourcePath = "reader.mist" };
        unit.Types.Add(owner);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        f.Model.Model.TaskDrops.RecordDrop(f.Risky);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        FieldEmitter.Emit(field, false, writer, diagnostics);
        ConstructorEmitter.Emit(ctor, owner, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var code = writer.ToString();
        Assert.Contains("readonly int Seen;", code);
        Assert.Contains("private Reader(__Allocation_Reader_0 _, int value)", code);
        Assert.Contains("this.Seen = value;", code);
        Assert.Contains(" = await ", code);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("field", "synchronous initializer")]
    [InlineData("object initializer", "object initializer")]
    [InlineData("constraint", "synchronous constructor constraint")]
    [InlineData("delegate", "synchronous delegate")]
    public void SynchronousConstructionSitesReportAtTheUse(string form, string reason)
    {
        var model = new HandBuiltModel().Model;
        var owner = HandBuiltModel.Class("Reader");
        var ctor = Constructor(owner);
        var site = HandBuiltModel.Node(40);
        var value = HandBuiltModel.Literal(ctor.ParametersList[0].Type, 4);
        var creation = new NewExpression(site, owner, [value], ctor,
            form == "object initializer" ? [new ObjectInitializerAssignment(site, "Value", value, value.Type)] : [], null);
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();

        switch(form)
        {
            case "field":
                _ = StatementHost.Emit(creation, "Initialize", owner, [], writer, diagnostics);
                break;
            case "object initializer":
                BodyEmitter.EmitExpression(creation, writer, diagnostics);
                break;
            case "constraint":
                owner.Assembly = model.AddSelfAssembly("probe");
                owner.ConstructorsList.Add(ctor);
                var generic = HandBuiltModel.Class("Factory");
                var parameter = new TypeParameter("T", 0, generic.Scope, generic);
                parameter.ConstraintsList.Add(new ConstructorConstraint([value.Type]));
                generic.TypeParametersList.Add(parameter);
                model.ConstructorConstraintClosures.RecordType(generic, [owner], site);
                _ = ConstraintClosureMap.Build(model, diagnostics);
                break;
            case "delegate":
                var lambda = new LambdaExpression(site, [], creation, null, false, new FunctionType([], owner));
                BodyEmitter.EmitExpression(lambda, writer, diagnostics);
                break;
        }

        var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(BackendDiagnostics.AsyncMemberPosition.Number, diagnostic.Number);
        Assert.Contains(reason, diagnostic.Message);
        Assert.Equal(40, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    private static Constructor Constructor(ConcreteType owner, ConstructorChainKind chain = ConstructorChainKind.None)
    {
        return new Constructor(owner.Name, owner, [new Parameter("n", new HandBuiltModel().Type("Int32"))],
            new MemberModifiers { IsAsync = true, Accessibility = Accessibility.Public })
        {
            DeclaringType = owner,
            ChainKind = chain,
            Body = HandBuiltModel.Block(),
        };
    }
}