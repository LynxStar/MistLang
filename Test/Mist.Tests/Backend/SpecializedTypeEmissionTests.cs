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
public sealed class SpecializedTypeEmissionTests
{
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };
    private static readonly MemberModifiers Private = new() { Accessibility = Accessibility.Private };
    private readonly HandBuiltModel built = new();
    private readonly Storm.Runtime.SyntaxNode node = HandBuiltModel.Node();

    [Theory]
    [InlineData("Int32", "String", "public Union_Int32_String Held;")]
    [InlineData("String", "Int32", "public Union_Int32_String Held;")]
    [InlineData("Int32", "Int32", "public int Held;")]
    [InlineData("Int32", "Int32", "public Probe.Cell<int> Boxed;")]
    public void AClosedInstanceSpellsItsUnionsAndConstructedTypesInFieldDeclarations(string first, string second, string expected)
    {
        var pair = Type("Pair<,>");
        var cell = Type("Cell<>");
        _ = DeclarationFragments.Parameter(cell, cell.Scope, "V");
        var t = DeclarationFragments.Parameter(pair, pair.Scope, "T");
        var r = DeclarationFragments.Parameter(pair, pair.Scope, "R");
        var union = built.Interner.GetOrCreateUnionType([t, r]);
        _ = AddField(pair, "Held", union, Public);
        _ = AddField(pair, "Boxed", built.Interner.GetOrCreateConstructedType(cell, [union]), Public);
        var instance = built.Interner.GetOrCreateConstructedType(pair, [built.Type(first), built.Type(second)]);

        Assert.Contains(expected, Emit(pair, instance), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Int32", "public int? Item;")]
    [InlineData("String", "public string? Item;")]
    public void OptionalFieldsUseTheClosedInstancesRepresentation(string argument, string expected)
    {
        var slot = Type("Slot<>");
        var parameter = DeclarationFragments.Parameter(slot, slot.Scope, "K");
        _ = AddField(slot, "Item", Optional(parameter), Public);
        var instance = built.Interner.GetOrCreateConstructedType(slot, [built.Type(argument)]);

        Assert.Contains(expected, Emit(slot, instance), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACallWithAnEnclosingConstraintHasItsHelperInTheSameCopy(bool constrained)
    {
        var box = Type("Box<>");
        var item = DeclarationFragments.Parameter(box, box.Scope, "T");
        _ = AddField(box, "item", Optional(item), Private);
        var integer = new StructType("Int32", "Standard", null, null, null);
        var instance = built.Interner.GetOrCreateConstructedType(box, [integer]);

        var helper = new Method("Read", integer, [], Private with { IsStatic = true })
        {
            DeclaringType = box,
            Body = DeclarationFragments.Returning(HandBuiltModel.Literal(integer, 1)),
        };
        var element = new TypeParameter("E", 0, box.Scope, null) { DeclaringMethod = helper };
        helper.TypeParametersList.Add(element);
        helper.ParametersList.Add(new Parameter("value", Optional(element)));
        box.MethodsList.Add(helper);

        var argument = item;
        if(constrained)
        {
            argument = new TypeParameter("T", 0, box.Scope, box) { EnclosingParameter = item };
            argument.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Struct));
        }

        var reference = new MethodReferenceExpression(node, helper, [argument]);
        var value = new DefaultExpression(node, Optional(argument));
        var check = new Method("Check", integer, [], Public)
        {
            DeclaringType = box,
            Body = DeclarationFragments.Returning(new InvocationExpression(node, reference, [value], integer, helper, [value.Type])),
        };
        if(constrained)
        {
            check.EnclosingConditions.Add(argument);
        }

        box.MethodsList.Add(check);
        built.Model.GenericCalls.Record(helper, [argument]);

        var emitted = Emit(box, instance);

        Assert.Contains("return Read__Standard_Int32(", emitted, StringComparison.Ordinal);
        Assert.Contains("private static int Read__Standard_Int32(int? value)", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AClosingThatBreaksAMembersConditionGetsNoCopyOfWhatOnlyThatMemberReaches(bool constructs)
    {
        var text = built.Type("String");
        var number = built.Type("Int32");
        var box = Type("Box<>");
        var item = DeclarationFragments.Parameter(box, box.Scope, "T");
        _ = AddField(box, "item", Optional(item), Private);
        var condition = new TypeParameter("T", 0, box.Scope, box) { EnclosingParameter = item };
        condition.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Struct));
        var cell = Type("Cell<>");
        _ = AddField(cell, "Held", Optional(DeclarationFragments.Parameter(cell, cell.Scope, "K")), Public);
        var helper = new Method("Read", number, [], Private with { IsStatic = true })
        {
            DeclaringType = box,
            DeclarationNode = node,
            Body = DeclarationFragments.Returning(HandBuiltModel.Literal(number, 1)),
        };
        var element = new TypeParameter("E", 0, box.Scope, null) { DeclaringMethod = helper };
        helper.TypeParametersList.Add(element);
        helper.ParametersList.Add(new Parameter("value", Optional(element)));
        box.MethodsList.Add(helper);
        IMistType argument = constructs ? built.Interner.GetOrCreateConstructedType(cell, [condition]) : condition;
        var value = new DefaultExpression(node, Optional(argument));
        var check = new Method("Check", number, [], Public)
        {
            DeclaringType = box,
            DeclarationNode = node,
            Body = DeclarationFragments.Returning(new InvocationExpression(node, new MethodReferenceExpression(node, helper, [argument]), [value], number, helper, [value.Type])),
        };
        check.EnclosingConditions.Add(condition);
        box.MethodsList.Add(check);
        built.Model.GenericCalls.Record(helper, [argument]);
        var integer = new StructType("Int32", "Standard", null, null, null);
        var met = built.Interner.GetOrCreateConstructedType(box, [integer]);
        var broken = built.Interner.GetOrCreateConstructedType(box, [text]);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Equal([constructs ? "Cell<int>" : "int"], UnionSpecialization.InstancesOf(helper).Select(arguments => TypeDisplay.Mist(arguments[0])));
        Assert.DoesNotContain(built.Interner.ConstructedTypes, type => ReferenceEquals(type.Definition, cell) && ReferenceEquals(type.TypeArguments[0], text));
        Assert.Contains("Check()", Emit(box, met), StringComparison.Ordinal);
        Assert.DoesNotContain("Check()", Emit(box, broken), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "private static extern ref int? __Probe_KeepInt32_item(Probe.Keep__Standard_Int32 target);")]
    [InlineData(true, "private static extern ref string? __Probe_KeptString_item(Probe.Kept__Standard_String target);")]
    [InlineData(true, "private static extern ref string? __Probe_KeepString_item(Probe.Keep__Standard_String target);")]
    public void ACopyAccessorUsesTheSpecializedOwnerWithoutAGenericHolder(bool generic, string expected)
    {
        var keep = Type("Keep<>");
        var item = DeclarationFragments.Parameter(keep, keep.Scope, "K");
        _ = AddField(keep, "item", Optional(item), Private);

        var clone = Type(generic ? "Kept<>" : "IntKeep");
        var closedArgument = built.Type(generic ? "String" : "Int32");
        IMistType cloneArgument = generic ? DeclarationFragments.Parameter(clone, clone.Scope, "X") : closedArgument;
        var source = built.Interner.GetOrCreateConstructedType(keep, [cloneArgument]);
        var cloneInstance = generic ? built.Interner.GetOrCreateConstructedType(clone, [closedArgument]) : null;
        var cloneType = generic ? built.Interner.GetOrCreateConstructedType(clone, [cloneArgument]) : (IMistType)clone;
        clone.CloneSource = keep;
        clone.CloneSourceType = source;
        _ = AddField(clone, "item", Optional(cloneArgument), Private);
        clone.CastOperatorsList.Add(new CastOperator(source, new Parameter("value", cloneType), isImplicit: true, Public with { IsStatic = true })
        {
            DeclaringType = clone,
            CopiesClone = true,
        });

        var emitted = Emit(clone, cloneInstance);

        Assert.Contains(expected, emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("static class", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACloneBodyReachesTheSpecializedSourceMembers(bool generic)
    {
        var held = Type("Held<>");
        var item = DeclarationFragments.Parameter(held, held.Scope, "K");
        var field = AddField(held, "item", Optional(item), Private);
        var integer = built.Type("Int32");
        var text = built.Type("String");
        var tag = new Property("Tag", integer, Private)
        {
            DeclaringType = held,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block() },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block() },
        };
        held.PropertiesList.Add(tag);
        var take = new Method("Take", integer, [new Parameter("value", field.Type)], Private) { DeclaringType = held };
        held.MethodsList.Add(take);
        held.MethodsList.Add(new Method("Take", integer, [new Parameter("value", Optional(text))], Private) { DeclaringType = held });
        var constructor = new Constructor("Held", held, [new Parameter("start", field.Type), new Parameter("tag", integer)], Private)
        {
            DeclaringType = held,
            Body = HandBuiltModel.Block(),
        };
        held.ConstructorsList.Add(constructor);

        var clone = Type(generic ? "Helded<>" : "IntHeld");
        var closedArgument = generic ? text : integer;
        IMistType cloneArgument = generic ? DeclarationFragments.Parameter(clone, clone.Scope, "Y") : closedArgument;
        var source = built.Interner.GetOrCreateConstructedType(held, [cloneArgument]);
        var cloneType = generic ? built.Interner.GetOrCreateConstructedType(clone, [cloneArgument]) : (IMistType)clone;
        var cloneInstance = generic ? built.Interner.GetOrCreateConstructedType(clone, [closedArgument]) : null;
        clone.CloneSource = held;
        clone.CloneSourceType = source;
        var optional = Optional(cloneArgument);
        _ = AddField(clone, "item", optional, Private);
        var marker = new Method("Clone", held, [], Public) { DeclaringType = held };
        var castIn = new CastOperator(cloneType, new Parameter("value", source), isImplicit: false, Public with { IsStatic = true })
        {
            DeclaringType = clone,
            ClonesThrough = marker,
            IsCalled = true,
            Body = HandBuiltModel.Block(
                new LocalDeclarationStatement(new LocalVariable("value", optional), new FieldReferenceExpression(node, field, optional)),
                new LocalDeclarationStatement(new LocalVariable("tag", integer), new PropertyReferenceExpression(node, tag))),
        };
        var local = new LocalVariable("copy", source);
        var reference = new LocalReferenceExpression(node, local);
        var argument = new FieldReferenceExpression(node, clone.FieldsList[0], optional);
        var creation = new NewExpression(node, source, [argument, HandBuiltModel.Literal(integer, 1)], constructor, [], [optional, integer]);
        var target = new MemberAccessExpression(node, reference, "Tag", integer, member: new PropertyResult(tag, source, []));
        var lookup = new MemberAccessExpression(node, reference, "Take", integer);
        var call = new InvocationExpression(node, lookup, [argument], integer, take, [optional]);
        var castOut = new CastOperator(source, new Parameter("value", cloneType), isImplicit: false, Public with { IsStatic = true })
        {
            DeclaringType = clone,
            ClonesThrough = marker,
            IsCalled = true,
            Body = HandBuiltModel.Block(new LocalDeclarationStatement(local, creation),
                new ExpressionStatement(new AssignmentExpression(node, target, call, integer)), new ReturnStatement(reference, source)),
        };
        clone.CastOperatorsList.AddRange([castIn, castOut]);

        var emitted = Emit(clone, cloneInstance);
        var stem = generic ? "HeldString" : "HeldInt32";
        var type = $"Probe.Held__Standard_{closedArgument.Name}";
        var value = generic ? "string?" : "int?";
        Assert.Contains($"private static extern ref {value} __In_Probe_{stem}_item({type} __target);", emitted, StringComparison.Ordinal);
        Assert.Contains($"private static extern {type} __Out_Probe_{stem}_new({value} start, int tag);", emitted, StringComparison.Ordinal);
        Assert.Contains($"private static extern int __In_Probe_{stem}_get_Tag({type} __target);", emitted, StringComparison.Ordinal);
        Assert.Contains($"private static extern void __Out_Probe_{stem}_set_Tag({type} __target, int value);", emitted, StringComparison.Ordinal);
        if(generic)
        {
            Assert.Contains("UnsafeAccessorKind.Method, Name = \"Take\u01C0K_s_b_svoid\")]", emitted, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("static class", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AClosedPackSpecializationIsRootedInBaseAndReturnTypePositions()
    {
        var integer = built.Type("Int32");
        var text = built.Type("String");
        var duo = Type("Duo<>");
        var pack = new TypeParameter("Ts", 0, duo.Scope, duo) { PackKind = TypePackKind.Unbracketed, PackLength = 2 };
        duo.TypeParametersList.Add(pack);
        _ = AddField(duo, "Second", Optional(pack.ElementAt(1)), Public);
        var arguments = new LiftedType(built.Type("Type"), new TypePackValue([integer, text]));
        var instance = built.Interner.GetOrCreateConstructedType(duo, [arguments]);
        var parameters = new TupleType([integer, text]);
        var constructor = new Constructor("Duo", duo, [new Parameter("values", parameters) { IsFlattened = true }], Public)
        {
            DeclaringType = duo,
        };

        var derived = Type("ClosedDuo");
        derived.Modifiers = Public;
        derived.BaseType = instance;
        derived.ConstructorsList.Clear();
        var chain = new Constructor(derived.Name, derived, [], Public)
        {
            DeclaringType = derived,
            Body = HandBuiltModel.Block(),
            ChainKind = ConstructorChainKind.Base,
            ChainedConstructor = constructor,
            ChainParameterTypes = [parameters],
        };
        chain.ChainArgumentsList.AddRange([HandBuiltModel.Literal(integer, 1), HandBuiltModel.Literal(text, "c")]);
        derived.ConstructorsList.Add(chain);
        derived.MethodsList.Add(new Method("Again", instance, [], Public)
        {
            DeclaringType = derived,
            Body = HandBuiltModel.Block(),
        });

        var emitted = Emit(derived, null);

        Assert.Contains("public class ClosedDuo : Probe.Duo__P2__Standard_Int32__Standard_String", emitted, StringComparison.Ordinal);
        Assert.Contains("public ClosedDuo() : base((1, \"c\"))", emitted, StringComparison.Ordinal);
        Assert.Contains("public Probe.Duo__P2__Standard_Int32__Standard_String Again()", emitted, StringComparison.Ordinal);
    }

    private ClassType Type(string name)
    {
        var type = CloneFragments.Class(name);
        type.Assembly = Source;
        _ = built.Model.RegisterType(type);
        return type;
    }

    private AbstractType Abstract(string name)
    {
        var type = new AbstractType(name, "Probe", new Scope(null), null, null) { Assembly = Source, Modifiers = Public };
        _ = built.Model.RegisterType(type);
        return type;
    }

    private IMistType Optional(IMistType type)
    {
        return built.Interner.GetOrCreateUnionType([type, built.Type("Void")]);
    }

    [Fact]
    public void AMappingFillsOnlyTheConditionedSlotItsClosingDeclares()
    {
        var text = built.Type("String");
        var put = Abstract("IPut<>");
        var item = DeclarationFragments.Parameter(put, put.Scope, "U");
        var closing = built.Interner.GetOrCreateConstructedType(put, [text]);
        var show = Type("Show");
        var any = DeclarationFragments.Method(show, "Any", text, text);
        var mappings = new[] { TypeParameterConstraintKind.Struct, TypeParameterConstraintKind.Class }.Select(condition =>
        {
            var slot = DeclarationFragments.Method(put, "Put", text, item);
            var assumption = new TypeParameter("U", 0, slot.Scope, put) { EnclosingParameter = item };
            assumption.ConstraintsList.Add(new KeywordConstraint(condition));
            slot.EnclosingConditions.Add(assumption);
            var closed = new Method("Put", text, any.ParametersList, Public) { DeclaringType = put, DeclarationNode = slot.DeclarationNode, SourceDeclaration = slot };
            closed.EnclosingConditions.Add(assumption);
            return new MethodMapping(any, closed, closing);
        });
        show.ConformancesList.Add(new ConformanceDeclaration(show, closing, "Probe", [.. mappings], [], node));

        var emitted = Emit(show, instance: null);

        Assert.Contains("string Probe.IPut__Standard_String.Put\u01C0U\u01C01(string p0) => this.Any(p0);", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("IPut__Standard_String.Put\u01C0U\u01C00", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("IPut__Standard_String.Put(", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AConformerRestatesAConditionedDefaultOnlyWhereItsClosingMeetsTheCondition(bool structure)
    {
        var contract = Abstract("IG<>");
        var item = DeclarationFragments.Parameter(contract, contract.Scope, "U");
        var show = QualifiedFixture.Default(contract, "Show", built.Type("Int32"));
        var assumption = new TypeParameter("U", 0, show.Scope, contract) { EnclosingParameter = item };
        assumption.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Struct));
        show.EnclosingConditions.Add(assumption);
        var box = Type("Box");
        box.BaseAbstractTypes.Add(built.Interner.GetOrCreateConstructedType(contract, [structure ? HandBuiltModel.Struct("Point") : Type("Word")]));

        Assert.Equal(structure, Emit(box, instance: null).Contains("public int Show()", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("T", "T\u03bbown")]
    [InlineData("V", "V")]
    public void ARestatedDefaultsOwnTypeParameterDoesNotHideTheConformers(string own, string expected)
    {
        var contract = Abstract("IG<>");
        var item = DeclarationFragments.Parameter(contract, contract.Scope, "U");
        var scope = new MethodScope(contract.Scope);
        var other = new TypeParameter(own, 0, scope, null);
        var show = new Method("Show", item, [new Parameter("other", other)], Public)
        {
            DeclaringType = contract,
            DeclarationNode = node,
            Scope = scope,
            Body = DeclarationFragments.Returning(HandBuiltModel.Literal(item)),
        };
        other.DeclaringMethod = show;
        show.TypeParametersList.Add(other);
        contract.MethodsList.Add(show);
        var box = Type("Box<>");
        var held = DeclarationFragments.Parameter(box, box.Scope, "T");
        box.BaseAbstractTypes.Add(built.Interner.GetOrCreateConstructedType(contract, [held]));

        Assert.Contains($"T Show<{expected}>({expected} other)", Emit(box, instance: null), StringComparison.Ordinal);
    }

    private static Field AddField(ConcreteType owner, string name, IMistType type, MemberModifiers modifiers)
    {
        var field = new Field(name, type, OwnershipKind.Unrestricted, modifiers) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        return field;
    }

    private string Emit(MemberType type, ConstructedType? instance)
    {
        var model = built.Model;
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        using var specialization = UnionSpecialization.Enter(model, diagnostics);
        List<MemberType> declared = [.. model.TypesByFQN.Values.OfType<MemberType>().Where(each => ReferenceEquals(each.Assembly, Source))];
        using var names = OverloadNames.Enter(OverloadNames.Families(declared, []), declared);
        using var specializing = instance is null ? null : TypeEmitter.Specializing(instance);
        TypeEmitter.EmitTypeBody(type, ConstraintClosureMap.Build(model, diagnostics), model.VariadicUses, writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}