// Tier 2 (Functional): the storage-write classification (unknown-type Requirement 9) over bodies built
// by hand -- effects read off each tree, edges substituted the way each site closes its callee, and the
// fixed point over them.

using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.StorageWrites;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed partial class StorageWriteSummaryTests
{
    private readonly BindingFragments fragments = new();

    private TypeInterner Interner => fragments.Built.Interner;

    private ClassType Int32 => fragments.Built.Type("Int32");

    private ClassType String => fragments.Built.Type("String");

    [Fact]
    public void AssigningAFieldWritesTheParametersItsTypeMentions()
    {
        var box = new Generic("Box", "T");
        var set = box.Method("Set", [new Parameter("value", box.T)], Body(Assign(box.ValueOf(This(box.Type)), Local("value", box.T))));
        var setCount = box.Method("SetCount", [new Parameter("n", Int32)], Body(Assign(box.CountOf(This(box.Type)), Local("n", Int32))));
        var bare = box.Method("Reset", [new Parameter("value", box.T)], Body(Assign(new FieldReferenceExpression(Node(), box.Value), Local("value", box.T))));
        var get = box.Method("Get", [], HandBuiltModel.Block(new ReturnStatement(box.ValueOf(This(box.Type)), box.T)));

        var writes = Solve(box.Roots(set, setCount, bare, get));

        Assert.Equal(Set(box.T), writes[(set, StorageAccess.Read)]);
        Assert.Empty(writes[(setCount, StorageAccess.Read)]);
        Assert.Equal(Set(box.T), writes[(bare, StorageAccess.Read)]);
        Assert.Empty(writes[(get, StorageAccess.Read)]);
    }

    [Fact]
    public void ACallInheritsItsCalleesClassificationThroughTheFixedPoint()
    {
        var box = new Generic("Box", "T");
        var set = box.Method("Set", [new Parameter("value", box.T)], Body(Assign(box.ValueOf(This(box.Type)), Local("value", box.T))));
        var forward = box.Method("Forward", [new Parameter("value", box.T)], Body(Call(Callee(This(box.Type), set), set, Local("value", box.T))));
        var relay = box.Method("Relay", [new Parameter("value", box.T)], Body(Call(Bare(forward), forward, Local("value", box.T))));
        var ping = box.Method("Ping", [], null);
        var pong = box.Method("Pong", [], Body(Call(Bare(ping), ping)));
        ping.Body!.Statements = [new ExpressionStatement(Call(Bare(pong), pong))];
        var mutual = box.Method("Mutual", [], null);
        var partner = box.Method("Partner", [], Body(Call(Bare(mutual), mutual), Assign(box.ValueOf(This(box.Type)), box.ValueOf(This(box.Type)))));
        mutual.Body!.Statements = [new ExpressionStatement(Call(Bare(partner), partner))];

        var writes = Solve(box.Roots(set, forward, relay, ping, pong, mutual, partner));

        Assert.Equal(Set(box.T), writes[(forward, StorageAccess.Read)]);
        Assert.Equal(Set(box.T), writes[(relay, StorageAccess.Read)]);
        Assert.Empty(writes[(ping, StorageAccess.Read)]);
        Assert.Empty(writes[(pong, StorageAccess.Read)]);
        Assert.Equal(Set(box.T), writes[(mutual, StorageAccess.Read)]);
        Assert.Equal(Set(box.T), writes[(partner, StorageAccess.Read)]);
    }

    /// <summary>
    /// Base names its parameter X and Derived names its own Y, and the base clause may wrap one in the
    /// other, so an inherited writer is attributed by the substitution the clause states, not by name.
    /// </summary>
    [Fact]
    public void AnInheritedCallIsSubstitutedThroughTheBaseClause()
    {
        var list = new Generic("List", "T");
        var baseType = new Generic("Base", "X");
        var keep = baseType.Method("Keep", [new Parameter("value", baseType.T)], Body(Assign(baseType.ValueOf(This(baseType.Type)), Local("value", baseType.T))));
        var derived = new Generic("Derived", "Y");
        derived.Type.BaseType = Interner.GetOrCreateConstructedType(baseType.Type, [derived.T]);
        var relay = derived.Method("Relay", [new Parameter("value", derived.T)], Body(Call(Bare(keep), keep, Local("value", derived.T))));
        var wrapped = new Generic("Wrapped", "Z");
        wrapped.Type.BaseType = Interner.GetOrCreateConstructedType(baseType.Type, [Interner.GetOrCreateConstructedType(list.Type, [wrapped.T])]);
        var listed = wrapped.Method("Relay", [], Body(Call(Callee(This(wrapped.Type), keep), keep, Local("items", Interner.GetOrCreateConstructedType(list.Type, [wrapped.T])))));
        var counted = wrapped.Method("Count", [], Body(Call(Callee(This(wrapped.Type), keep), keep, Local("items", Interner.GetOrCreateConstructedType(list.Type, [Int32])))));

        var writes = Solve([.. baseType.Roots(keep), .. derived.Roots(relay), .. wrapped.Roots(listed, counted)]);

        Assert.Equal(Set(derived.T), writes[(relay, StorageAccess.Read)]);
        Assert.Equal(Set(wrapped.T), writes[(listed, StorageAccess.Read)]);
        Assert.Equal(Set(wrapped.T), writes[(counted, StorageAccess.Read)]);
    }

    [Fact]
    public void TwoParametersAreClassifiedIndependently()
    {
        var pair = new Generic("Pair", "A", "B");
        var second = pair.Field("second", pair.Type.TypeParametersList[1]);
        var setFirst = pair.Method("SetFirst", [new Parameter("a", pair.T)], Body(Assign(pair.ValueOf(This(pair.Type)), Local("a", pair.T))));
        var setSecond = pair.Method("SetSecond", [new Parameter("b", second.Type)], Body(Assign(FieldOf(This(pair.Type), second, pair.Type), Local("b", second.Type))));

        var writes = Solve(pair.Roots(setFirst, setSecond));

        Assert.Equal(Set(pair.T), writes[(setFirst, StorageAccess.Read)]);
        Assert.Equal(Set(pair.Type.TypeParametersList[1]), writes[(setSecond, StorageAccess.Read)]);
    }

    /// <summary>
    /// An operator is reached by its declaration, and the operand closes its owner: a wrapper's V stands
    /// where the operator's owner names T, or X on a base the operand's type derives from.
    /// </summary>
    [Fact]
    public void AnOperatorCallIsAnEdgeToTheSelectedDeclaration()
    {
        var box = new Generic("Box", "T");
        var self = Interner.GetOrCreateConstructedType(box.Type, [box.T]);
        var plus = box.Operator(OperatorKind.Plus, self, [new Parameter("left", self), new Parameter("right", self)],
            Body(Assign(FieldOf(Local("left", self), box.Value, box.Type), FieldOf(Local("right", self), box.Value, box.Type))));
        var equal = box.Operator(OperatorKind.EqualEqual, Int32, [new Parameter("left", self), new Parameter("right", self)], Body());
        var derived = new Generic("Derived", "W");
        derived.Type.BaseType = Interner.GetOrCreateConstructedType(box.Type, [derived.T]);
        var wrapper = new Generic("Wrapper", "V");
        var inner = Interner.GetOrCreateConstructedType(box.Type, [wrapper.T]);
        var combine = wrapper.Method("Combine", [new Parameter("other", inner)],
            Body(Binary(Local("inner", inner), BinaryOperatorKind.Add, Local("other", inner), inner, plus)));
        var same = wrapper.Method("Same", [new Parameter("other", inner)],
            Body(Binary(Local("inner", inner), BinaryOperatorKind.Equal, Local("other", inner), Int32, equal)));
        var inherited = Interner.GetOrCreateConstructedType(derived.Type, [wrapper.T]);
        var merge = wrapper.Method("Merge", [new Parameter("other", inherited)],
            Body(Binary(Local("mine", inherited), BinaryOperatorKind.Add, Local("other", inherited), inner, plus)));

        var writes = Solve([.. box.Roots(plus, equal), .. wrapper.Roots(combine, same, merge)]);

        Assert.Equal(Set(wrapper.T), writes[(combine, StorageAccess.Read)]);
        Assert.Empty(writes[(same, StorageAccess.Read)]);
        Assert.Equal(Set(wrapper.T), writes[(merge, StorageAccess.Read)]);
    }

    [Fact]
    public void AccessorsAreClassifiedPerDirection()
    {
        var box = new Generic("Box", "T");
        var lazy = box.Property("Lazy", box.T,
            getter: Body(Assign(box.ValueOf(This(box.Type)), box.ValueOf(This(box.Type)))),
            setter: Body(Assign(box.CountOf(This(box.Type)), Local("value", Int32))));
        var reads = box.Method("Reads", [], Body(PropertyOf(This(box.Type), lazy, box.Type)));
        var assigns = box.Method("Assigns", [new Parameter("value", box.T)], Body(Assign(PropertyOf(This(box.Type), lazy, box.Type), Local("value", box.T))));
        var indexer = box.Indexer(getter: HandBuiltModel.Block(new ReturnStatement(box.ValueOf(This(box.Type)), box.T)), setter: Body(Assign(box.ValueOf(This(box.Type)), Local("value", box.T))));
        var peeks = box.Method("Peeks", [], Body(Index(This(box.Type), indexer, box.T)));
        var stores = box.Method("Stores", [new Parameter("value", box.T)], Body(Assign(Index(This(box.Type), indexer, box.T), Local("value", box.T))));

        var writes = Solve([.. box.AccessorRoots(lazy), .. box.AccessorRoots(indexer), .. box.Roots(reads, assigns, peeks, stores)]);

        Assert.Equal(Set(box.T), writes[(lazy, StorageAccess.Read)]);
        Assert.Empty(writes[(lazy, StorageAccess.Write)]);
        Assert.Equal(Set(box.T), writes[(reads, StorageAccess.Read)]);
        Assert.Empty(writes[(assigns, StorageAccess.Read)]);
        Assert.Empty(writes[(indexer, StorageAccess.Read)]);
        Assert.Equal(Set(box.T), writes[(indexer, StorageAccess.Write)]);
        Assert.Empty(writes[(peeks, StorageAccess.Read)]);
        Assert.Equal(Set(box.T), writes[(stores, StorageAccess.Read)]);
    }

    /// <summary>
    /// The conservative rule <see cref="StorageEffects"/> states, and no more: an argument typed
    /// <c>string</c> is no write, however the callee is typed.
    /// </summary>
    [Fact]
    public void ACalleeWithoutABodyWritesWhatItsArgumentsMention()
    {
        var box = new Generic("Box", "T");
        var console = HandBuiltModel.Class("Console");
        var writeLine = new Method("WriteLine", Int32, [new Parameter("value", UnknownType.Instance)], DeclarationFragments.Public with { IsStatic = true });
        var print = box.Method("Print", [], Body(Call(Callee(new TypeReferenceExpression(Node(), console), writeLine), writeLine, box.ValueOf(This(box.Type)))));
        var describe = box.Method("Describe", [], Body(Call(Callee(new TypeReferenceExpression(Node(), console), writeLine), writeLine, HandBuiltModel.Literal(String, "box"))));
        var invoke = box.Method("Invoke", [], Body(new InvocationExpression(Node(), Local("callback", Int32), [box.ValueOf(This(box.Type))], Int32, method: null, parameterTypes: null)));

        var writes = Solve(box.Roots(print, describe, invoke));

        Assert.Equal(Set(box.T), writes[(print, StorageAccess.Read)]);
        Assert.Empty(writes[(describe, StorageAccess.Read)]);
        Assert.Equal(Set(box.T), writes[(invoke, StorageAccess.Read)]);
    }

    [Fact]
    public void AConstructorWritesItsParametersAndWhatItChainsTo()
    {
        var baseType = new Generic("Base", "X");
        var baseConstructor = baseType.Constructor([new Parameter("first", baseType.T)], Body());
        var derived = new Generic("Derived", "Y");
        derived.Type.BaseType = Interner.GetOrCreateConstructedType(baseType.Type, [derived.T]);
        var chained = derived.Constructor([], Body());
        chained.ChainedConstructor = baseConstructor;
        var plainType = new Generic("Plain", "Z");
        var plain = plainType.Constructor([], Body());

        var writes = Gather(baseType, derived, plainType);

        Assert.Equal(Set(baseType.T), writes[(baseConstructor, StorageAccess.Read)]);
        Assert.Equal(Set(derived.T), writes[(chained, StorageAccess.Read)]);
        Assert.Empty(writes[(plain, StorageAccess.Read)]);
    }

    [Fact]
    public void ACoalescingAssignmentAndARefArgumentWrite()
    {
        var box = new Generic("Box", "T");
        var fill = box.Method("Fill", [new Parameter("value", box.T)], Body(new AssignmentExpression(Node(), box.ValueOf(This(box.Type)), Local("value", box.T), box.T, isCoalescing: true)));
        var take = box.Method("Take", [new Parameter("slot", box.T, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref))], Body());
        var lend = box.Method("Lend", [new Parameter("slot", box.T)], Body());
        var borrow = box.Method("Borrow", [], Body(Call(Bare(take), take, box.ValueOf(This(box.Type)))));
        var share = box.Method("Share", [], Body(Call(Bare(lend), lend, box.ValueOf(This(box.Type)))));

        var writes = Solve(box.Roots(fill, take, lend, borrow, share));

        Assert.Equal(Set(box.T), writes[(fill, StorageAccess.Read)]);
        Assert.Equal(Set(box.T), writes[(borrow, StorageAccess.Read)]);
        Assert.Empty(writes[(share, StorageAccess.Read)]);
    }

    /// <summary>
    /// A helper that stores into a list it is handed writes the caller's T when the caller hands it a
    /// list of T.
    /// </summary>
    [Fact]
    public void AGenericMethodIsClassifiedOverItsOwnParameterAndClosedAtTheCall()
    {
        var list = new Generic("List", "T");
        var add = new Method("Add", Int32, [new Parameter("item", list.T)], DeclarationFragments.Public) { DeclaringType = list.Type, Scope = new MethodScope(list.Type.Scope) };
        list.Type.MethodsList.Add(add);
        var helper = HandBuiltModel.Class("Helper");
        var fill = new Method("Fill", Int32, [], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = helper, Scope = new MethodScope(helper.Scope), Body = HandBuiltModel.Block() };
        var u = BindingFragments.Parameter(fill, "U");
        var items = Interner.GetOrCreateConstructedType(list.Type, [u]);
        fill.ParametersList.Add(new Parameter("list", items));
        fill.ParametersList.Add(new Parameter("item", u));
        fill.Body!.Statements = [new ExpressionStatement(Call(Callee(Local("list", items), add), add, Local("item", u)))];
        helper.MethodsList.Add(fill);
        var box = new Generic("Box", "T");
        var mine = Interner.GetOrCreateConstructedType(list.Type, [box.T]);
        var store = box.Method("Store", [], Body(Call(Callee(new TypeReferenceExpression(Node(), helper), fill, box.T), fill, Local("items", mine), box.ValueOf(This(box.Type)))));
        var count = box.Method("Count", [], Body(Call(Callee(new TypeReferenceExpression(Node(), helper), fill, Int32), fill, Local("numbers", Interner.GetOrCreateConstructedType(list.Type, [Int32])), Local("n", Int32))));

        var writes = Solve([new StorageWriteRoot(fill, StorageAccess.Read, fill.Body, helper, Set(u)), .. box.Roots(store, count)]);

        Assert.Equal(Set(u), writes[(fill, StorageAccess.Read)]);
        Assert.Equal(Set(box.T), writes[(store, StorageAccess.Read)]);
        Assert.Empty(writes[(count, StorageAccess.Read)]);
    }

    [Fact]
    public void AnInitializerWritesForAConstructionWhetherOrNotItsTypeDeclaresAConstructor()
    {
        var cell = new Generic("Cell", "T");
        var overwrite = cell.Method("Overwrite", [new Parameter("next", cell.T)], Body(Assign(cell.ValueOf(This(cell.Type)), Local("next", cell.T))));
        var declared = new Generic("Declared", "D");
        declared.Field("tag", Int32).Initializer = Call(Callee(New(cell, declared.T, constructor: null), overwrite), overwrite, Local("seed", declared.T));
        var constructor = declared.Constructor([], Body());
        var implicitly = new Generic("Implicit", "I");
        implicitly.Field("tag", Int32).Initializer = Call(Callee(New(cell, implicitly.T, constructor: null), overwrite), overwrite, Local("seed", implicitly.T));
        var plain = new Generic("Plain", "P");
        plain.Field("tag", Int32).Initializer = HandBuiltModel.Literal(Int32, 0);
        var outer = new Generic("Outer", "U");
        var makeDeclared = outer.Method("MakeDeclared", [], Body(New(declared, outer.T, constructor)));
        var makeImplicit = outer.Method("MakeImplicit", [], Body(New(implicitly, outer.T, constructor: null)));
        var makePlain = outer.Method("MakePlain", [], Body(New(plain, outer.T, constructor: null)));

        var writes = Gather(cell, declared, implicitly, plain, outer);

        Assert.Equal(Set(outer.T), writes[(makeDeclared, StorageAccess.Read)]);
        Assert.Equal(Set(outer.T), writes[(makeImplicit, StorageAccess.Read)]);
        Assert.Empty(writes[(makePlain, StorageAccess.Read)]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnImplicitChainRunsTheBaseConstructorAndItsInitializers(bool writesInBody)
    {
        var baseType = new Generic("Base", "X");
        var write = Assign(new FieldReferenceExpression(Node(), baseType.Value), new FieldReferenceExpression(Node(), baseType.Value));
        var baseConstructor = baseType.Constructor([], writesInBody ? Body(write) : Body());
        baseType.Count.Initializer = writesInBody ? null : write;
        var unwritten = Derived("Unwritten", baseType);
        var noClause = unwritten.Constructor([], Body());
        var shared = Derived("Shared", baseType);
        var sharedConstructor = shared.Constructor([], Body(), isStatic: true);
        var undeclared = Derived("Undeclared", baseType);
        var grandchild = Derived("Grandchild", undeclared);
        var outer = new Generic("Outer", "U");
        var makeUnwritten = outer.Method("MakeUnwritten", [], Body(New(unwritten, outer.T, noClause)));
        var makeGrandchild = outer.Method("MakeGrandchild", [], Body(New(grandchild, outer.T, constructor: null)));

        var writes = Gather(baseType, unwritten, shared, undeclared, grandchild, outer);

        Assert.Equal(Set(baseType.T), writes[(baseConstructor, StorageAccess.Read)]);
        Assert.Equal(Set(unwritten.T), writes[(noClause, StorageAccess.Read)]);
        Assert.Empty(writes[(sharedConstructor, StorageAccess.Read)]);
        Assert.Equal(Set(undeclared.T), writes[(undeclared.Type, StorageAccess.Read)]);
        Assert.Equal(Set(outer.T), writes[(makeUnwritten, StorageAccess.Read)]);
        Assert.Equal(Set(outer.T), writes[(makeGrandchild, StorageAccess.Read)]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADefaultStartedFromTheBasesDefaultRunsItsInitializersAndNotItsConstructor(bool writesInInitializer)
    {
        var baseType = new Generic("Base", "X");
        var write = Assign(new FieldReferenceExpression(Node(), baseType.Value), new FieldReferenceExpression(Node(), baseType.Value));
        var baseConstructor = baseType.Constructor([], Body(write));
        baseType.Type.DefaultBlock = new DefaultBlock([], BindingFragments.At<DefaultBlockDeclarationNode>());
        baseType.Count.Initializer = writesInInitializer ? write : null;
        var derived = Derived("Derived", baseType);

        var writes = Gather(baseType, derived);

        Assert.Equal(Set(baseType.T), writes[(baseConstructor, StorageAccess.Read)]);
        Assert.Equal(writesInInitializer ? Set(derived.T) : Set(), writes[(derived.Type, StorageAccess.Read)]);
    }

    [Theory]
    [InlineData("the method's default", true)]
    [InlineData("the default of a method that calls it", true)]
    [InlineData("the default of a method that calls itself at a larger type", true)]
    [InlineData("a field left to its default", true)]
    [InlineData("a field left to its default beside a constructor", true)]
    [InlineData("a field of a type that defaults it", true)]
    [InlineData("the method's default", false)]
    [InlineData("a field of a type that defaults it", false)]
    public void ADefaultOfATypeParameterRunsTheInitializersOfWhatACallerClosesItWith(string defaulted, bool writesInInitializer)
    {
        var baseType = new Generic("Base", "X");
        baseType.Count.Initializer = writesInInitializer
            ? Assign(new FieldReferenceExpression(Node(), baseType.Value), new FieldReferenceExpression(Node(), baseType.Value))
            : null;
        var holder = new Generic("Holder", "H");
        var made = new Generic("Made", "M");
        var constructor = made.Constructor([], Body());
        var helper = new Generic("Helper", "Z");
        var make = helper.Method("Make", [], null);
        var u = BindingFragments.Parameter(make, "U");
        make.Body!.Statements = Body(new DefaultExpression(Node(), u)).Statements;
        var twice = helper.Method("Twice", [], null);
        var v = BindingFragments.Parameter(twice, "V");
        twice.Body!.Statements = Body(Call(Callee(This(helper.Type), make, v), make)).Statements;
        var loop = helper.Method("Loop", [], null);
        var w = BindingFragments.Parameter(loop, "W");
        loop.Body!.Statements = Body(Call(Callee(This(helper.Type), loop, closed(holder, w)), loop), new DefaultExpression(Node(), w)).Statements;
        var outer = new Generic("Outer", "T");
        var filled = closed(baseType, outer.T);
        var reaches = outer.Method("Reaches", [], Body(defaulted switch
        {
            "the method's default" => Call(Callee(This(helper.Type), make, filled), make),
            "the default of a method that calls it" => Call(Callee(This(helper.Type), twice, filled), twice),
            "the default of a method that calls itself at a larger type" => Call(Callee(This(helper.Type), loop, filled), loop),
            "a field left to its default" => New(holder, filled, constructor: null),
            "a field left to its default beside a constructor" => New(made, filled, constructor),
            "a field of a type that defaults it" => Call(Callee(This(helper.Type), make, closed(holder, filled)), make),
            _ => throw new ArgumentOutOfRangeException(nameof(defaulted)),
        }));
        var settled = outer.Method("Settled", [], Body(Call(Callee(This(helper.Type), make, closed(baseType, Int32)), make), New(holder, Int32, constructor: null)));

        var writes = Gather(baseType, holder, made, helper, outer);

        Assert.Equal(writesInInitializer ? Set(outer.T) : Set(), writes[(reaches, StorageAccess.Read)]);
        Assert.Empty(writes[(settled, StorageAccess.Read)]);
        Assert.Empty(writes[(make, StorageAccess.Read)]);

        ConstructedType closed(Generic type, IMistType argument)
        {
            return Interner.GetOrCreateConstructedType(type.Type, [argument]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConstructionRunsNoStaticInitializer(bool isStatic)
    {
        var fieldBase = new Generic("FieldBase", "X");
        var fieldConstructor = fieldBase.Constructor([], Body());
        fieldBase.Field("Tag", Int32, isStatic).Initializer = Assign(new FieldReferenceExpression(Node(), fieldBase.Value), new FieldReferenceExpression(Node(), fieldBase.Value));
        var propertyBase = new Generic("PropertyBase", "X");
        propertyBase.AutoProperty("Tag", Int32, isStatic).Initializer = Assign(new FieldReferenceExpression(Node(), propertyBase.Value), new FieldReferenceExpression(Node(), propertyBase.Value));
        var fieldDerived = Derived("FieldDerived", fieldBase);
        var propertyDerived = Derived("PropertyDerived", propertyBase);
        var outer = new Generic("Outer", "U");
        var makeField = outer.Method("MakeField", [], Body(New(fieldDerived, outer.T, constructor: null)));
        var makeProperty = outer.Method("MakeProperty", [], Body(New(propertyDerived, outer.T, constructor: null)));

        var writes = Gather(fieldBase, propertyBase, fieldDerived, propertyDerived, outer);

        Assert.Equal(isStatic ? Set() : Set(fieldBase.T), writes[(fieldConstructor, StorageAccess.Read)]);
        Assert.Equal(isStatic ? Set() : Set(outer.T), writes[(makeField, StorageAccess.Read)]);
        Assert.Equal(isStatic ? Set() : Set(outer.T), writes[(makeProperty, StorageAccess.Read)]);
    }

    private Generic Derived(string name, Generic baseType)
    {
        var derived = new Generic(name, "D");
        derived.Type.BaseType = Interner.GetOrCreateConstructedType(baseType.Type, [derived.T]);
        return derived;
    }

    private Dictionary<(object, StorageAccess), HashSet<TypeParameter>> Solve(IReadOnlyList<StorageWriteRoot> roots)
    {
        return StorageWriteSummaries.Solve(roots, fragments.Builder);
    }

    private Dictionary<(object, StorageAccess), HashSet<TypeParameter>> Gather(params Generic[] types)
    {
        var source = new MistAssembly("Probe", MistAssemblyKind.Self);
        var complete = new HashSet<object>(ReferenceEqualityComparer.Instance);

        foreach(var generic in types)
        {
            generic.Type.Assembly = source;
            _ = fragments.Built.Model.RegisterType(generic.Type);
            complete.UnionWith(generic.Type.MethodsList);
            complete.UnionWith(generic.Type.ConstructorsList);
            complete.UnionWith(generic.Type.FieldsList);
            complete.UnionWith(generic.Type.PropertiesList);
            complete.UnionWith(generic.Type.DefaultBlock?.Entries ?? []);
        }

        return Solve(StorageWriteRoots.Gather(fragments.Builder, complete));
    }

    private NewExpression New(Generic type, IMistType argument, Constructor? constructor)
    {
        return new NewExpression(Node(), Interner.GetOrCreateConstructedType(type.Type, [argument]), [], constructor, [], parameterTypes: null);
    }

    private static HashSet<TypeParameter> Set(params TypeParameter[] parameters)
    {
        return new HashSet<TypeParameter>(parameters, ReferenceEqualityComparer.Instance);
    }

    private static SyntaxNode Node()
    {
        return HandBuiltModel.Node();
    }

    private static ThisExpression This(MistType owner)
    {
        return new ThisExpression(Node(), owner);
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(Node(), new LocalVariable(name, type));
    }

    private static MemberAccessExpression FieldOf(Expression receiver, Field field, MemberType declaring)
    {
        return new MemberAccessExpression(Node(), receiver, field.Name, field.Type, member: new FieldResult(field, declaring, []));
    }

    private static MemberAccessExpression PropertyOf(Expression receiver, Property property, MemberType declaring)
    {
        return new MemberAccessExpression(Node(), receiver, property.Name, property.Type, member: new PropertyResult(property, declaring, []));
    }

    private static IndexExpression Index(Expression receiver, Indexer indexer, IMistType type)
    {
        return new IndexExpression(Node(), receiver, HandBuiltModel.Literal(indexer.ParametersList[0].Type, 0), type) { Indexer = indexer };
    }

    private static AssignmentExpression Assign(Expression target, Expression value)
    {
        return new AssignmentExpression(Node(), target, value, target.Type);
    }

    private static MemberAccessExpression Callee(Expression receiver, Method method, params IMistType[] typeArguments)
    {
        return new MemberAccessExpression(Node(), receiver, method.Name, method.ReturnType, typeArguments);
    }

    private static MethodReferenceExpression Bare(Method method)
    {
        return new MethodReferenceExpression(Node(), method);
    }

    private static InvocationExpression Call(Expression callee, Method method, params Expression[] arguments)
    {
        return new InvocationExpression(Node(), callee, arguments, method.ReturnType, method, method.ParametersList.ConvertAll(parameter => parameter.Type));
    }

    private static BinaryExpression Binary(Expression left, BinaryOperatorKind kind, Expression right, IMistType type, Operator selected)
    {
        return new BinaryExpression(Node(), left, kind, right, type) { Operator = selected };
    }

    private static Block Body(params Expression[] expressions)
    {
        return HandBuiltModel.Block(expressions.Select(expression => (Statement)new ExpressionStatement(expression)).ToArray());
    }

    private sealed class Generic
    {
        public Generic(string name, params string[] parameterNames)
        {
            Type = UnknownViewDecisionTests.Generic($"{name}<{new string(',', parameterNames.Length - 1)}>", null, parameterNames);
            Value = Field("Value", T);
            Count = Field("Count", new HandBuiltModel().Type("Int32"));
        }

        public ClassType Type { get; }

        public TypeParameter T => Type.TypeParametersList[0];

        public Field Value { get; }

        public Field Count { get; }

        public MemberAccessExpression ValueOf(Expression receiver)
        {
            return FieldOf(receiver, Value, Type);
        }

        public MemberAccessExpression CountOf(Expression receiver)
        {
            return FieldOf(receiver, Count, Type);
        }

        public Field Field(string name, IMistType type, bool isStatic = false)
        {
            var field = new Field(name, type, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsStatic = isStatic }) { DeclaringType = Type };
            Type.FieldsList.Add(field);
            return field;
        }

        public Method Method(string name, IReadOnlyList<Parameter> parameters, Block? body, IMistType? returns = null)
        {
            var method = new Method(name, returns ?? new HandBuiltModel().Type("Int32"), [.. parameters], DeclarationFragments.Public)
            {
                DeclaringType = Type,
                Scope = new MethodScope(Type.Scope),
                Body = body ?? HandBuiltModel.Block(),
            };
            Type.MethodsList.Add(method);
            return method;
        }

        public Operator Operator(OperatorKind kind, IMistType returns, List<Parameter> parameters, Block body)
        {
            var declared = new Operator(kind, returns, parameters, DeclarationFragments.Public with { IsStatic = true })
            {
                DeclaringType = Type,
                Scope = new MethodScope(Type.Scope),
                Body = body,
            };
            Type.OperatorsList.Add(declared);
            return declared;
        }

        public CastOperator Conversion(IMistType from, IMistType to, bool isImplicit, Block body)
        {
            var conversion = new CastOperator(to, new Parameter("value", from), isImplicit, DeclarationFragments.Public with { IsStatic = true })
            {
                DeclaringType = Type,
                Scope = new MethodScope(Type.Scope),
                Body = body,
            };
            Type.CastOperatorsList.Add(conversion);
            return conversion;
        }

        public Constructor Constructor(IReadOnlyList<Parameter> parameters, Block? body, bool isStatic = false)
        {
            var constructor = new Constructor(Type.Name, Type, [.. parameters], DeclarationFragments.Public with { IsStatic = isStatic })
            {
                DeclaringType = Type,
                Scope = new MethodScope(Type.Scope),
                Body = body,
            };
            Type.ConstructorsList.Add(constructor);
            return constructor;
        }

        public Property Property(string name, IMistType type, Block getter, Block setter)
        {
            var property = new Property(name, type, DeclarationFragments.Public)
            {
                DeclaringType = Type,
                Getter = new PropertyAccessor { Body = getter },
                Setter = new PropertyAccessor { Body = setter },
            };
            Type.PropertiesList.Add(property);
            return property;
        }

        public Property AutoProperty(string name, IMistType type, bool isStatic)
        {
            var property = new Property(name, type, DeclarationFragments.Public with { IsStatic = isStatic })
            {
                DeclaringType = Type,
                Getter = new PropertyAccessor { IsAuto = true },
            };
            Type.PropertiesList.Add(property);
            return property;
        }

        public Indexer Indexer(Block getter, Block setter)
        {
            var indexer = new Indexer(T, [new Parameter("index", new HandBuiltModel().Type("Int32"))], DeclarationFragments.Public)
            {
                DeclaringType = Type,
                Getter = new PropertyAccessor { Body = getter },
                Setter = new PropertyAccessor { Body = setter },
            };
            Type.IndexersList.Add(indexer);
            return indexer;
        }

        public List<StorageWriteRoot> Roots(params Method[] methods)
        {
            var scope = new HashSet<TypeParameter>(Type.TypeParametersList, ReferenceEqualityComparer.Instance);

            return methods.Select(method => new StorageWriteRoot(method, StorageAccess.Read, method.Body, Type, scope)).ToList();
        }

        public List<StorageWriteRoot> AccessorRoots(object member)
        {
            var (getter, setter) = member switch
            {
                Property property => (property.Getter, property.Setter),
                Indexer indexer => (indexer.Getter, indexer.Setter),
                _ => throw new ArgumentOutOfRangeException(nameof(member)),
            };
            var scope = new HashSet<TypeParameter>(Type.TypeParametersList, ReferenceEqualityComparer.Instance);

            return
            [
                new StorageWriteRoot(member, StorageAccess.Read, getter!.Body, Type, scope),
                new StorageWriteRoot(member, StorageAccess.Write, setter!.Body, Type, scope),
            ];
        }
    }
}