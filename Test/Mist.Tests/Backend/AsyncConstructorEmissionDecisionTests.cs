using System.Text.RegularExpressions;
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

/// <summary>
/// A suspending constructor is emitted as an allocation constructor, a static awaitable factory and an initializer, and
/// MIST0627 refuses the positions whose call shape, storage or evaluation order those cannot preserve. Each refusal
/// is paired with its nearest admission.
/// </summary>
[Trait("Tier", "2")]
public sealed class AsyncConstructorEmissionDecisionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("open class", "protected")]
    [InlineData("sealed class", "private")]
    [InlineData("struct", "private")]
    public void TheAllocationPathIsVisibleToDerivedTypesOnlyWhenTheOwnerCanBeDerived(string shape, string access)
    {
        ConcreteType owner = shape == "struct" ? HandBuiltModel.Struct("Meter") : HandBuiltModel.Class("Meter");
        if(shape == "sealed class")
        {
            owner.Modifiers = new MemberModifiers { IsSealed = true };
        }

        var code = Admitted(Constructor(owner), owner);

        Assert.Contains($"\n{access} readonly struct __Allocation_Meter_17 {{ }}\n", "\n" + code);
        Assert.Contains($"\n{access} Meter(__Allocation_Meter_17 _) {{ }}\n", "\n" + code);
    }

    [Theory]
    [InlineData(ConstructorChainKind.None, "Meter(__Allocation_Meter_9 _) { }", null)]
    [InlineData(ConstructorChainKind.Base, "Meter(__Allocation_Meter_9 _)  : base(default(__Allocation_Base_5)){ }", "await base.__Initialize_Base_5(4);")]
    [InlineData(ConstructorChainKind.This, "Meter(__Allocation_Meter_9 _)  : this(default(__Allocation_Meter_5)){ }", "await this.__Initialize_Meter_5(4);")]
    public void TheAllocationAndInitializerFollowTheAwaitedChainOnTheSameReceiver(ConstructorChainKind chain, string allocation, string? awaited)
    {
        var parent = HandBuiltModel.Class("Base");
        var owner = HandBuiltModel.Class("Meter", parent);
        var constructor = Constructor(owner, chain, offset: 9);
        if(chain != ConstructorChainKind.None)
        {
            constructor.ChainedConstructor = Constructor(chain == ConstructorChainKind.Base ? parent : owner, offset: 5);
            constructor.ChainArgumentsList.Add(HandBuiltModel.Literal(f.Int32, 4));
        }
        else
        {
            owner.BaseType = null;
        }

        var code = Admitted(constructor, owner);

        Assert.Contains($"protected {allocation}\n", code);
        Assert.Equal(awaited is not null, code.Contains("await base.", StringComparison.Ordinal) || code.Contains("await this.", StringComparison.Ordinal));
        if(awaited is not null)
        {
            Assert.Contains(awaited, code);
        }
    }

    [Fact]
    public void TheAllocationHandsAGenericBaseTheZeroOfItsArgument()
    {
        var need = HandBuiltModel.Class("Need");
        need.ConstructorsList.Add(new Constructor(need.Name, need, [new Parameter("n", f.Int32)], default) { DeclaringType = need });
        var parent = HandBuiltModel.Class("Base<>");
        parent.FieldsList.Add(new Field("Held", DeclarationFragments.Parameter(parent, parent.Scope, "T"), default, default) { DeclaringType = parent });
        var owner = HandBuiltModel.Class("Meter");
        owner.BaseType = new ConstructedType(parent, [need]);

        var code = Admitted(Constructor(owner), owner);

        Assert.Contains("protected Meter(__Allocation_Meter_17 _)  : base(() => default(Need)!){ }\n", code);
    }

    [Theory]
    [InlineData(true, " : base(() => Inner.__CreateDefault())")]
    [InlineData(false, "")]
    public void TheAllocationHandsAnImplicitlyChainedBaseTheDefaultsItsStorageStartsFrom(bool stored, string chain)
    {
        var shapes = new GenericDefaultShapes();
        var parent = shapes.Type("Base");
        var parameter = GenericDefaultShapes.Parameter(parent);
        _ = GenericDefaultShapes.Slot(parent, "V", stored ? parameter : shapes.Integer);
        var owner = HandBuiltModel.Class("Meter", GenericDefaultShapes.Construct(parent, shapes.Inner()));

        var code = Admitted(Constructor(owner), owner);

        Assert.Contains($"protected Meter(__Allocation_Meter_17 _) {chain}{{ }}\n", code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ConstructorChainKind.None, true)]
    [InlineData(ConstructorChainKind.Base, true)]
    [InlineData(ConstructorChainKind.This, false)]
    public void AThisChainLeavesFieldInitializationToTheChainedInitializer(ConstructorChainKind chain, bool initializesFields)
    {
        var parent = HandBuiltModel.Class("Base");
        var owner = HandBuiltModel.Class("Reader", parent);
        owner.FieldsList.Add(new Field("Value", f.Int32, default, new MemberModifiers()) { DeclaringType = owner });
        var constructor = Constructor(owner, chain, offset: 9);
        if(chain != ConstructorChainKind.None)
        {
            constructor.ChainedConstructor = Constructor(chain == ConstructorChainKind.Base ? parent : owner, offset: 5);
            constructor.ChainArgumentsList.Add(HandBuiltModel.Literal(f.Int32, 4));
        }
        else
        {
            owner.BaseType = null;
        }

        var code = Admitted(constructor, owner);

        Assert.Equal(initializesFields, code.Contains("this.Value = ", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AStructStartsWithOnlyItsInitializedRelevantStorageConstructed(bool initialized, bool property)
    {
        var counted = f.RelevantStruct("Counted");
        var owner = f.RelevantStruct("Meter");
        f.AddSourceTypes(owner, counted);
        var initializer = initialized ? LifetimeFragments.Made(counted) : null;
        var slot = new Field("Slot", counted, default, default) { DeclaringType = owner, Initializer = property ? null : initializer };
        owner.FieldsList.Add(slot);
        var stored = new Property("Stored", counted, default)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
            Initializer = initializer,
        };
        if(property)
        {
            owner.PropertiesList.Add(stored);
        }

        var constructor = Constructor(owner);
        constructor.Body!.Statements = [LifetimeFragments.Run(LifetimeFragments.Store(slot, LifetimeFragments.Made(counted)))];

        var code = Admitted(constructor, owner);

        var state = Regex.Match(code, @"MistConstruction\.State (\w+) = MistConstruction\.State\.NewValue\(\);").Groups[1].Value;
        var key = property ? ConstructionLowering.PropertyKey(stored) : ConstructionLowering.FieldKey(slot);
        Assert.NotEmpty(state);
        Assert.Equal(initialized, code.Contains($"MistConstruction.State.Field(ref {state}, {key}) = true;", StringComparison.Ordinal));
        Assert.Contains($"Slot, ref MistConstruction.State.Field(ref {state}, {ConstructionLowering.FieldKey(slot)}))", code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStructReceiverThatMayBeAliasedIsInitializedInsideTheFactorysCell(bool byRef)
    {
        var owner = HandBuiltModel.Struct("Meter");
        var parameter = byRef ? new Parameter("n", f.Int32, new ParameterModifier(false, true, default, ByRefDirection.Ref)) : new Parameter("n", f.Int32);
        var constructor = Constructor(owner);
        constructor.ParametersList[0] = parameter;

        var code = Admitted(constructor, owner);

        Assert.Equal(byRef, code.Contains("(new Meter(default(__Allocation_Meter_17)))", StringComparison.Ordinal));
        Assert.Equal(!byRef, code.Contains("return new Meter(default(__Allocation_Meter_17)).__Initialize_Meter_17(n);", StringComparison.Ordinal));
        Assert.Equal(!byRef, code.Contains("__Initialize_Meter_17(int n)", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("class", "var @this = new Ring(default(__Allocation_Ring_17), __Capacity);")]
    [InlineData("struct", "return new Cell<TN>(default(__Allocation_Cell_17), __N).__Initialize_Cell_17(n);")]
    [InlineData("aliased struct", "(new Cell<TN>(default(__Allocation_Cell_17), __N));")]
    [InlineData("readonly class", "return new Ring(default(__Allocation_Ring_17), __Capacity, ")]
    public void TheFactoryTakesTheSlotsAndTheAllocationStoresThem(string shape, string allocated)
    {
        var slots = new HandBuiltSlots();
        ConcreteType owner = shape.EndsWith("struct", StringComparison.Ordinal)
            ? ValueRouteProbes.Cell(slots, out var slot) : ValueRouteProbes.Ring(slots, out slot);
        owner.BaseType = null;
        var name = owner is StructType ? "Cell" : "Ring";
        var constructor = Constructor(owner);
        if(shape == "aliased struct")
        {
            constructor.ParametersList[0] = new Parameter("n", f.Int32, new ParameterModifier(false, true, default, ByRefDirection.Ref));
        }
        else if(shape == "readonly class")
        {
            f.Int32.Modifiers = new MemberModifiers { IsIntrinsic = true };
            var field = new Field("Seen", f.Int32, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = true }) { DeclaringType = owner };
            owner.FieldsList.Add(field);
            var target = new FieldReferenceExpression(HandBuiltModel.Node(), field);
            constructor = Constructor(owner, body: HandBuiltModel.Block(LifetimeFragments.Run(new AssignmentExpression(target.Node, target, HandBuiltModel.Literal(f.Int32, 4), f.Int32))));
        }

        using var routes = SlotRoutes.Enter([slot]);
        var hidden = SlotRoutes.Hidden(slot);

        var code = Admitted(constructor, owner);

        Assert.Contains($" {name}(__Allocation_{name}_17 _, int {hidden}", code, StringComparison.Ordinal);
        Assert.Contains(owner is StructType ? $"this.{hidden}ǀ = unchecked((int)({hidden} - " : $"this.{hidden} = {hidden};", code, StringComparison.Ordinal);
        Assert.Matches($@"__Create_{name}_17\(int {hidden}, (ref |System\.Runtime\.CompilerServices\.StrongBox<int> )?(int )?n\)", code);
        Assert.Contains(allocated, code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ConstructorChainKind.None, ") : base(3)", true)]
    [InlineData(ConstructorChainKind.Base, ") : base(default(__Allocation_Ring_5), 3)", true)]
    [InlineData(ConstructorChainKind.This, ") : this(default(__Allocation_Meter_5), __N)", false)]
    public void TheAllocationHandsEachChainedConstructorTheSlotsItStores(ConstructorChainKind chain, string handed, bool stores)
    {
        var slots = new HandBuiltSlots();
        var ring = ValueRouteProbes.Ring(slots, out var capacity);
        var owner = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Meter"), "N", slots.Int);
        owner.BaseType = slots.Closed(ring, slots.Literal(3));
        var constructor = Constructor(owner, chain);
        if(chain != ConstructorChainKind.None)
        {
            constructor.ChainedConstructor = Constructor(chain == ConstructorChainKind.Base ? ring : owner, offset: 5);
            constructor.ChainArgumentsList.Add(HandBuiltModel.Literal(f.Int32, 4));
        }

        using var routes = SlotRoutes.Enter([capacity, owner.TypeParametersList[0]]);

        var code = Admitted(constructor, owner).Replace("  : ", " : ", StringComparison.Ordinal);

        Assert.Contains(handed, code, StringComparison.Ordinal);
        Assert.Equal(stores, code.Contains("this.__N = __N;", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AParameterTheFactoryOwnsEndsWhereAnInitializerThrowsDuringAllocation(bool isStruct)
    {
        ConcreteType owner = isStruct ? HandBuiltModel.Struct("Meter") : HandBuiltModel.Class("Meter");
        owner.BaseType = null;
        owner.FieldsList.Add(new Field("Value", f.Int32, default, new MemberModifiers()) { DeclaringType = owner, Initializer = f.Call(f.Risky) });
        var constructor = Constructor(owner);
        constructor.ParametersList[0] = LifetimeFragments.Owned("a", f.Token);

        var code = Admitted(constructor, owner);

        Assert.Matches(@"try\s*\{\s*@this = new Meter\(default\(__Allocation_Meter_17\)\);\s*\}\s*catch\s*\{\s*a\.Drop\(\);\s*throw;", code);
    }

    [Theory]
    [InlineData(Accessibility.Public, false, true)]
    [InlineData(Accessibility.Protected, false, true)]
    [InlineData(Accessibility.Internal, false, false)]
    [InlineData(Accessibility.Private, false, false)]
    [InlineData(Accessibility.Public, true, false)]
    public void OnlyALibraryConstructorCallableOutsideTheAssemblyIsRefused(Accessibility accessibility, bool application, bool refused)
    {
        var owner = HandBuiltModel.Class("Reader");
        owner.Assembly = new MistAssembly("Library", MistAssemblyKind.Self) { IsLibrary = !application };
        var constructor = Constructor(owner, accessibility: accessibility);

        Expect(constructor, owner, refused ? "an externally callable library constructor" : null);
    }

    [Theory]
    [InlineData("ref struct owner", "a constructor with stack-bound storage")]
    [InlineData("ref struct parameter", "a constructor with stack-bound storage")]
    [InlineData("out parameter", "a constructor parameter with an unsupported passing direction for stack-bound storage")]
    [InlineData("undirected ref parameter", "a constructor parameter with an unsupported passing direction for stack-bound storage")]
    [InlineData("ref parameter", null)]
    [InlineData("in parameter", null)]
    public void StackBoundStorageAndUncarriedDirectionsAreRefusedButRefAndInAreAdmitted(string form, string? position)
    {
        var owner = HandBuiltModel.Class("Reader");
        var constructor = Constructor(owner);
        var direction = form switch
        {
            "out parameter" => ByRefDirection.Out,
            "ref parameter" => ByRefDirection.Ref,
            "in parameter" => ByRefDirection.In,
            _ => ByRefDirection.None,
        };
        if(form == "ref struct owner")
        {
            var meter = HandBuiltModel.Struct("Reader");
            meter.Modifiers = new MemberModifiers { IsRef = true };
            constructor = Constructor(meter);
            Expect(constructor, meter, position);
            return;
        }

        constructor.ParametersList[0] = form == "ref struct parameter"
            ? new Parameter("n", f.Lease)
            : new Parameter("n", f.Int32, new ParameterModifier(direction == ByRefDirection.In, true, default, direction));

        Expect(constructor, owner, position);
    }

    [Theory]
    [InlineData("readonly struct", true)]
    [InlineData("readonly field", true)]
    [InlineData("getter-only auto property", true)]
    [InlineData("init auto property", true)]
    [InlineData("static readonly field", false)]
    [InlineData("settable auto property", false)]
    [InlineData("computed property", false)]
    public void StorageOnlyAConstructorMayWriteIsRefused(string form, bool refused)
    {
        ConcreteType owner = form == "readonly struct" ? HandBuiltModel.Struct("Reader") : HandBuiltModel.Class("Reader");
        var auto = new PropertyAccessor { IsAuto = true };
        switch(form)
        {
            case "readonly struct":
                owner.Modifiers = new MemberModifiers { IsReadonly = true };
                break;
            case "readonly field":
            case "static readonly field":
                owner.FieldsList.Add(new Field("Value", f.Int32, default, new MemberModifiers { IsReadonly = true, IsStatic = form == "static readonly field" }) { DeclaringType = owner });
                break;
            case "getter-only auto property":
                owner.PropertiesList.Add(new Property("Value", f.Int32, default) { DeclaringType = owner, Getter = auto });
                break;
            case "init auto property":
                owner.PropertiesList.Add(new Property("Value", f.Int32, default) { DeclaringType = owner, Getter = auto, Setter = new PropertyAccessor { IsAuto = true, IsInit = true } });
                break;
            case "settable auto property":
                owner.PropertiesList.Add(new Property("Value", f.Int32, default) { DeclaringType = owner, Getter = auto, Setter = new PropertyAccessor { IsAuto = true } });
                break;
            case "computed property":
                owner.PropertiesList.Add(new Property("Value", f.Int32, default)
                {
                    DeclaringType = owner,
                    Getter = new PropertyAccessor { Body = HandBuiltModel.Block(LifetimeFragments.Return(HandBuiltModel.Literal(f.Int32, 1))) },
                });
                break;
        }

        Expect(Constructor(owner), owner, refused ? "constructor-only storage" : null);
    }

    [Theory]
    [InlineData("default constraint", true)]
    [InlineData("constructor constraint", true)]
    [InlineData("unconstrained", false)]
    public void ATypeParameterWitnessStoredByTheOwnerIsRefused(string form, bool refused)
    {
        var owner = HandBuiltModel.Class("Reader");
        var parameter = new TypeParameter("T", 0, owner.Scope, owner);
        switch(form)
        {
            case "default constraint":
                parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Default));
                break;
            case "constructor constraint":
                parameter.ConstraintsList.Add(new ConstructorConstraint([f.Int32]));
                break;
        }

        owner.TypeParametersList.Add(parameter);

        Expect(Constructor(owner), owner, refused ? "a constructor requiring hidden witnesses" : null);
    }

    [Theory]
    [InlineData("derived", true)]
    [InlineData("chained", true)]
    [InlineData("copyable", false)]
    public void AnAwaitedChainCannotLendAParameterThatMustKeepItsOriginalLocation(string form, bool refused)
    {
        var linear = f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var copyable = HandBuiltModel.OwnedStruct("Gauge");
        var parent = HandBuiltModel.Class("Base");
        var owner = HandBuiltModel.Class("Derived", parent);
        var parameter = LifetimeFragments.Owned("p", form == "derived" ? linear : copyable, OwnershipKind.Borrowed);
        var constructor = Constructor(owner, ConstructorChainKind.Base);
        constructor.ParametersList[0] = parameter;
        constructor.ChainedConstructor = Constructor(parent);
        constructor.ChainedConstructor.ParametersList[0] = LifetimeFragments.Owned("item", form == "chained" ? linear : copyable, OwnershipKind.Borrowed);
        constructor.ChainArgumentsList.Add(LifetimeFragments.Ref(parameter));

        Expect(constructor, owner, refused ? "a constructor chain with a computed argument or a parameter passed by location" : null);
    }

    [Theory]
    [InlineData("readonly construction base", true)]
    [InlineData("plain base", false)]
    [InlineData("synchronous this", true)]
    [InlineData("struct return", true)]
    [InlineData("struct return inside a lambda", false)]
    [InlineData("struct with a base", true)]
    [InlineData("struct without a base", false)]
    public void InitializationThatMustCompleteSynchronouslyIsRefused(string form, bool refused)
    {
        f.Int32.Modifiers = new MemberModifiers { IsIntrinsic = true };
        ConcreteType owner;
        Constructor constructor;
        switch(form)
        {
            case "readonly construction base":
            case "plain base":
                var parent = HandBuiltModel.Class("Base");
                owner = HandBuiltModel.Class("Derived", parent);
                constructor = Constructor(owner, ConstructorChainKind.Base);
                constructor.ChainedConstructor = Constructor(parent);
                if(form == "readonly construction base")
                {
                    var field = new Field("Seen", f.Int32, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = true }) { DeclaringType = parent };
                    parent.FieldsList.Add(field);
                    var target = new FieldReferenceExpression(HandBuiltModel.Node(), field);
                    var source = new Parameter("n", f.Int32);
                    constructor.ChainedConstructor = Constructor(parent,
                        body: HandBuiltModel.Block(LifetimeFragments.Run(new AssignmentExpression(target.Node, target, LifetimeFragments.Ref(source), f.Int32))));
                    constructor.ChainedConstructor.ParametersList[0] = source;
                    Assert.NotNull(ReadonlyConstruction.For(constructor.ChainedConstructor, parent));
                }

                constructor.ChainArgumentsList.Add(HandBuiltModel.Literal(f.Int32, 4));
                break;
            case "synchronous this":
                owner = HandBuiltModel.Class("Reader");
                constructor = Constructor(owner, ConstructorChainKind.This);
                constructor.ChainedConstructor = new Constructor("Reader", owner, [new Parameter("m", f.Int32)], default) { DeclaringType = owner, Body = HandBuiltModel.Block() };
                constructor.ChainArgumentsList.Add(HandBuiltModel.Literal(f.Int32, 4));
                break;
            case "struct with a base":
            case "struct without a base":
                owner = HandBuiltModel.Struct("Meter");
                if(form == "struct with a base")
                {
                    owner.BaseType = HandBuiltModel.Struct("Gauge");
                }

                constructor = Constructor(owner);
                Assert.False(AsyncConstruction.Applies(AsyncConstruction.Chained(constructor)));
                break;
            default:
                owner = HandBuiltModel.Struct("Meter");
                var exit = new ReturnStatement(null, null);
                constructor = Constructor(owner, body: form == "struct return"
                    ? HandBuiltModel.Block(exit)
                    : HandBuiltModel.Block(LifetimeFragments.Run(new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(exit), false, new FunctionType([], f.Void)))));
                break;
        }

        Expect(constructor, owner, refused ? "a constructor chain or struct return requiring synchronous initialization" : null);
    }

    private static void Expect(Constructor constructor, ConcreteType owner, string? position)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        AsyncConstructorEmitter.Emit(constructor, owner, writer, diagnostics);

        if(position is null)
        {
            Assert.Empty(diagnostics.ToImmutableArray());
            Assert.Contains($"__Create_{owner.Name}_17(", writer.ToString());
            return;
        }

        var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(BackendDiagnostics.AsyncMemberPosition.Number, diagnostic.Number);
        Assert.Equal($"The C# backend cannot carry this asynchronous operation through {position}.", diagnostic.Message);
        Assert.Equal(17, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        Assert.Equal(string.Empty, writer.ToString());
    }

    private static string Admitted(Constructor constructor, ConcreteType owner)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        AsyncConstructorEmitter.Emit(constructor, owner, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().ReplaceLineEndings("\n");
    }

    private Constructor Constructor(
        ConcreteType owner, ConstructorChainKind chain = ConstructorChainKind.None, int offset = 17, Accessibility accessibility = Accessibility.Public,
        Block? body = null)
    {
        return new Constructor(owner.Name, owner, [new Parameter("n", f.Int32)],
            new MemberModifiers { IsAsync = true, Accessibility = accessibility })
        {
            DeclaringType = owner,
            DeclarationNode = HandBuiltModel.Node(offset),
            ChainKind = chain,
            Body = body ?? HandBuiltModel.Block(),
        };
    }
}