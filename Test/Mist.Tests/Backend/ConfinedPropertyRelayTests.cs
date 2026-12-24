using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ConfinedPropertyRelayTests
{
    private const string Passed = "<Clr.Converter.Descriptor>";

    private readonly HandBuiltModel built = new();
    private readonly MistAssembly self;
    private readonly CompilationUnit unit = new() { SourcePath = "outer.mist" };
    private readonly ClassType descriptor;
    private readonly AbstractType hold;
    private readonly ClassType outer;

    public ConfinedPropertyRelayTests()
    {
        self = built.Model.AddSelfAssembly("probe");
        self.CompilationUnits.Add(unit);
        var converter = new ClassType("Converter", "Clr", new Scope(null), null, null) { Assembly = MistAssembly.Ambient, Modifiers = Public };
        descriptor = new ClassType("Descriptor", "Clr", new Scope(converter.Scope), converter, null)
        {
            Assembly = MistAssembly.Ambient,
            Modifiers = Public with { Accessibility = Accessibility.Protected },
        };
        converter.NestedTypes.Add(descriptor);
        hold = Register(new AbstractType("IHold<>", "Probe", new Scope(null), null, null));
        hold.TypeParametersList.Add(new TypeParameter("E", 0, hold.Scope, hold));
        outer = Register(new ClassType("Outer", "Probe", new Scope(null), null, null) { BaseType = converter });
        unit.Types.AddRange([hold, outer]);
    }

    [Theory]
    [InlineData(false, false, false, "()")]
    [InlineData(true, false, false, "()")]
    [InlineData(false, false, true, "().\u01C0Value")]
    [InlineData(true, false, true, "(out _).\u01C0Value")]
    [InlineData(true, true, true, "()")]
    public void AReadOutsideTheConformerNamesARelay(bool isStruct, bool isRef, bool isWritten, string read)
    {
        var (one, held) = Conform(isStruct, isRef, isWritten);
        var access = Access(one, held);
        Use(outer, one, "Outside", descriptor, Returning(access));
        Use(one, one, "Inside", descriptor, Returning(access));

        var lines = Emit(outer).Split('\n').Select(line => line.Trim()).ToList();

        Assert.Contains(lines, line => line.StartsWith("private ", StringComparison.Ordinal) && line.Contains("Clr.Converter.Descriptor __Held_One0", StringComparison.Ordinal));
        Assert.Single(lines, $"return one.__Held_One0_confined{Passed}{read};");
        Assert.Single(lines, "return one.__Held_One0;");
        if(read == "()")
        {
            Assert.Single(lines, "internal \u01C0Result __Held_One0_confined<\u01C0Result>() => (\u01C0Result)(object)this.__Held_One0!;");
        }
        else
        {
            Assert.Single(lines, "public \u01C0Result \u01C0Value { get => (\u01C0Result)(object)self.__Held_One0!; set => self.__Held_One0 = (Clr.Converter.Descriptor)(object)value!; }");
        }
    }

    [Theory]
    [InlineData(false, false, false, "one.__Held_One0_confined<Clr.Converter.Descriptor>().\u01C0Value = value;")]
    [InlineData(true, false, false, "one.__Held_One0_confined<Clr.Converter.Descriptor>(out _).\u01C0Value = value;")]
    [InlineData(true, false, true, "one.__Held_One0_confined<Clr.Converter.Descriptor>(await value);")]
    [InlineData(true, true, false, "one.__Held_One0_confined<Clr.Converter.Descriptor>(value);")]
    public void AWriteOutsideTheConformerNamesARelay(bool isStruct, bool isRef, bool awaits, string written)
    {
        var (one, held) = Conform(isStruct, isRef, isWritten: true);
        var task = built.Type("Task<>");
        task.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant, IsIntrinsic = true };
        var drop = new Method("Drop", descriptor, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = task };
        IMistType passed = awaits ? built.Interner.GetOrCreateConstructedType(task, [descriptor]) : descriptor;
        var value = new Parameter("value", passed);
        Expression stored = Local("value", passed);
        if(awaits)
        {
            stored = new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), stored, "Drop", descriptor), [], descriptor, drop, []);
        }

        Use(outer, one, "Outside", built.Type("Void"), HandBuiltModel.Block(new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), Access(one, held), stored, descriptor))), value);

        Assert.Contains(written, Emit(outer), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false, "one.__Held_One0_confined<Clr.Converter.Descriptor>().\u01C0Value = value;")]
    [InlineData(true, false, "one.__Held_One0_confined<Clr.Converter.Descriptor>(out _).\u01C0Value = value;")]
    [InlineData(true, true, "one.__Held_One0_confined<Clr.Converter.Descriptor>(value);")]
    public void TheRelayOfAPropertyWithoutAGetterReadsNothing(bool isStruct, bool isRef, string written)
    {
        var (one, held) = Conform(isStruct, isRef, isWritten: true, isRead: false);
        var store = new AssignmentExpression(HandBuiltModel.Node(), Access(one, held), Local("value", descriptor), descriptor);
        Use(outer, one, "Outside", built.Type("Void"), HandBuiltModel.Block(new ExpressionStatement(store)), new Parameter("value", descriptor));

        var emitted = Emit(outer);

        Assert.Contains(written, emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("(\u01C0Result)(object)", emitted, StringComparison.Ordinal);
        Assert.Equal(!isRef, emitted.Contains("\u01C0Value { set => self.__Held_One0 = (Clr.Converter.Descriptor)(object)value!; }", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, "ref", "ref")]
    [InlineData(true, "ref readonly", "in")]
    public void TheViewOfAStructHoldsTheLocationItsThisAllows(bool isReadonly, string location, string passed)
    {
        var (one, _) = Conform(isStruct: true, isRef: false, isWritten: true);
        one.Modifiers = one.Modifiers with { IsReadonly = isReadonly };

        var emitted = Emit(outer);

        Assert.Contains($"__Held_One0_confinedView<\u01C0Result>({location} Probe.Outer.One self)", emitted, StringComparison.Ordinal);
        Assert.Contains($"private readonly {location} Probe.Outer.One self = ref self;", emitted, StringComparison.Ordinal);
        Assert.Contains($"{{ view = new({passed} this); return ref view; }}", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void APatternOutsideTheConformerReadsTheRelayAsAnExpression()
    {
        var (one, held) = Conform(isStruct: false, isRef: false, isWritten: false);
        var read = new PropertySubpattern(HandBuiltModel.Node(), "Held", new TypeTestPattern(HandBuiltModel.Node(), descriptor, binding: null), descriptor, new PropertyResult(held, hold, []));
        var test = new IsPatternExpression(HandBuiltModel.Node(), Local("one", one), new PropertyPattern(HandBuiltModel.Node(), one, [read]), built.Type("Boolean"));
        Use(outer, one, "Outside", built.Type("Boolean"), Returning(test));

        var emitted = Emit(outer);

        Assert.Contains($".__Held_One0_confined{Passed}()", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("Held:", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AConformerWrittenOncePerClosingKeepsItsRelay()
    {
        var (one, held) = Conform(isStruct: false, isRef: false, isWritten: false);
        var parameter = new TypeParameter("T", 0, one.Scope, one);
        one.TypeParametersList.Add(parameter);
        one.FieldsList.Add(new Field("Kept", built.Interner.GetOrCreateUnionType([parameter, built.Type("Int32")]), OwnershipKind.Unrestricted, Public) { DeclaringType = one });
        var closed = built.Interner.GetOrCreateConstructedType(one, [built.Type("String")]);
        Use(outer, closed, "Outside", descriptor, Returning(Access(closed, held)));

        var emitted = Emit(outer);

        _ = Assert.Single(emitted.Split("internal \u01C0Result __Held_One0_confined<\u01C0Result>() =>").Skip(1));
        Assert.Contains($"return one.__Held_One0_confined{Passed}();", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AUseWhereTheHiddenTypeCannotBeNamedIsRefusedOnce(bool isNested)
    {
        var (one, held) = Conform(isStruct: false, isRef: false, isWritten: true);
        var program = Register(new ClassType("Program", "Probe", new Scope(null), null, null));
        unit.Types.Add(program);
        var user = program;
        if(isNested)
        {
            user = Register(new ClassType("Inner", "Probe", new Scope(outer.Scope), outer, null));
            outer.NestedTypes.Add(user);
        }

        Use(user, one, "Outside", descriptor, Returning(Access(one, held)));
        var diagnostics = new DiagnosticBag();

        _ = Emit(isNested ? outer : program, diagnostics);
        _ = Emit(isNested ? outer : program, diagnostics);

        if(isNested)
        {
            Assert.Empty(diagnostics.ToImmutableArray());
            return;
        }

        var refusal = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal("MIST0729", refusal.Number.Value);
        Assert.Contains("'Held' of 'One'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("'Descriptor'", refusal.Message, StringComparison.Ordinal);
    }

    private (ConcreteType One, Property Held) Conform(bool isStruct, bool isRef, bool isWritten, bool isRead = true)
    {
        ConcreteType one = isStruct ? Register(new StructType("One", "Probe", new Scope(outer.Scope), outer, null))
            : Register(new ClassType("One", "Probe", new Scope(outer.Scope), outer, null));
        one.Modifiers = Public with { IsRef = isRef };
        outer.NestedTypes.Add(one);
        var closing = new ConstructedType(hold, [descriptor]);
        one.BaseAbstractTypes.Add(closing);
        var slot = declare(hold, hold.TypeParametersList[0], null);
        _ = declare(one, descriptor, closing);
        return (one, slot);

        Property declare(MemberType declaring, IMistType type, IMistType? answered)
        {
            var isBodied = answered is not null;
            var property = new Property("Held", type, isBodied ? Public with { Accessibility = Accessibility.Private } : Public)
            {
                DeclaringType = declaring,
                ImplementedClosing = answered,
                Getter = !isRead ? null : isBodied ? new PropertyAccessor { Body = Returning(new DefaultExpression(HandBuiltModel.Node(), type)) } : new PropertyAccessor(),
                Setter = !isWritten ? null : isBodied ? new PropertyAccessor { Body = HandBuiltModel.Block() } : new PropertyAccessor(),
            };
            declaring.PropertiesList.Add(property);
            return property;
        }
    }

    private MemberAccessExpression Access(IMistType one, Property held)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), Local("one", one), held.Name, descriptor, member: new PropertyResult(held, hold, []));
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }

    private static void Use(ConcreteType user, IMistType one, string name, IMistType returns, Block body, params Parameter[] passed)
    {
        user.MethodsList.Add(new Method(name, returns, [new Parameter("one", one), .. passed], Public with { Accessibility = Accessibility.Private }) { DeclaringType = user, Body = body });
    }

    private T Register<T>(T type) where T : MemberType
    {
        type.Assembly = self;
        type.Modifiers = Public;
        _ = built.Model.RegisterType(type);
        return type;
    }

    private string Emit(ClassType type, DiagnosticBag? diagnostics = null)
    {
        var writer = new CSharpWriter();
        diagnostics ??= new DiagnosticBag();
        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        TypeEmitter.EmitTypeBody(type, ConstraintClosureMap.Build(built.Model, diagnostics), built.Model.VariadicUses, writer, diagnostics);
        return writer.ToString().ReplaceLineEndings("\n");
    }
}