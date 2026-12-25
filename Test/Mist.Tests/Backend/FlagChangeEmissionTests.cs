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
public sealed class FlagChangeEmissionTests
{
    private readonly FlagsFragments f = new();
    private readonly HandBuiltModel model;
    private readonly EnumType access;
    private readonly ClassType holder = HandBuiltModel.Class("Holder");

    private IMistType Boolean => model.Type("Boolean");

    public FlagChangeEmissionTests()
    {
        model = f.Built;
        access = f.Access;
        access.Assembly = new MistAssembly("Probe", MistAssemblyKind.Ambient);
    }

    [Theory]
    [InlineData("local", "x")]
    [InlineData("field", "h.Held")]
    [InlineData("element", "items[0]")]
    [InlineData("property", "h.Marks")]
    [InlineData("indexer", "h[0]")]
    public void AConstantChangeIsTheCSharpOperator(string target, string storage)
    {
        AssertEmits($"{storage} |= Probe.Access.Read;", Change(Target(target), Constant("Read"), On(true)));
        AssertEmits($"{storage} &= ~Probe.Access.Read;", Change(Target(target), Constant("Read"), On(false)));
        AssertEmits($"{storage} |= m;", Change(Target(target), Local("m"), On(true)));
        AssertEmits($"{storage} &= ~(Probe.Access.Read | m);", Change(Target(target),
            new FlagsLiteralExpression(HandBuiltModel.Node(), [Constant("Read"), Local("m")], access), On(false)));
    }

    [Fact]
    public void AsAValueAChangeIsTheBoolAssigned()
    {
        Assert.Equal("(x |= Probe.Access.Read, true).Item2", Render(Change(Local("x"), Constant("Read"), On(true))));
        Assert.Equal("(h.Marks &= ~m, false).Item2", Render(Change(Target("property"), Local("m"), On(false))));
        Assert.Equal("MistFlags.Change(ref x, m, on)", Render(Change(Local("x"), Local("m"), On("on"))));
    }

    [Theory]
    [InlineData("local", "x")]
    [InlineData("field", "h.Held")]
    [InlineData("element", "items[0]")]
    [InlineData("writable ref", "x")]
    public void AVariableIsPassedByReferenceAheadOfWhatRuns(string target, string storage)
    {
        AssertEmits($"MistFlags.Change(ref {storage}, Wanted(), On());", Change(Target(target), Call("Wanted", access), Call("On", Boolean)));
        AssertEmits($"MistFlags.Change(ref {storage}, Wanted(), true);", Change(Target(target), Call("Wanted", access), On(true)));
    }

    [Fact]
    public void APropertyIsReadOnceAfterTheValueAndWrittenOnceAfterTheRead()
    {
        AssertEmits("_ = ((Load(), Wanted(), On()) switch { (var __e1, var __e2, var __e3) => (__e1.Marks = MistFlags.With(__e1.Marks, __e2, __e3), __e3).Item2 });",
            Change(Marks(Call("Load", holder)), Call("Wanted", access), Call("On", Boolean)));
        AssertEmits("_ = (On() switch { var __e1 => (this.Marks = MistFlags.With(this.Marks, Probe.Access.Read, __e1), __e1).Item2 });",
            Change(Marks(new ThisExpression(HandBuiltModel.Node(), holder)), Constant("Read"), Call("On", Boolean)));
    }

    [Fact]
    public void AnIndexerEvaluatesItsReceiverAndIndexOnceAheadOfTheValue()
    {
        AssertEmits("_ = ((Load(), Next(), On()) switch { (var __e1, var __e2, var __e3) => (__e1[__e2] = MistFlags.With(__e1[__e2], Probe.Access.Read, __e3), __e3).Item2 });",
            Change(Item(Call("Load", holder), Call("Next", model.Type("Int32"))), Constant("Read"), Call("On", Boolean)));
    }

    [Theory]
    [InlineData("property", "h, (object?)null, (__t, __k) => __Out_Probe_Holder_get_Marks(__t), (__t, __k, __v) => __Out_Probe_Holder_set_Marks(__t, __v)")]
    [InlineData("indexer", "h, 0, (__t, __k) => __Out_Probe_Holder_get_Item(__t, __k), (__t, __k, __v) => __Out_Probe_Holder_set_Item(__t, __k, __v)")]
    public void APrivateAccessorAConversionReachesIsCalledOnceEachWay(string target, string reached)
    {
        var bound = reached.Replace("h, ", "__e1, ", StringComparison.Ordinal);
        AssertReached($"(h switch {{ var __e1 => (__Out_Updated({bound}, __o => MistFlags.With(__o, Probe.Access.Read, true), false), true).Item2 }})",
            Change(Target(target, Accessibility.Private), Constant("Read"), On(true)));
        AssertReached($"((h, Wanted(), On()) switch {{ (var __e1, var __e2, var __e3) => (__Out_Updated({bound}, __o => MistFlags.With(__o, __e2, __e3), false), __e3).Item2 }})",
            Change(Target(target, Accessibility.Private), Call("Wanted", access), Call("On", Boolean)));
    }

    [Fact]
    public void AFlagsVariableTheGetterCouldChangeIsReadAheadOfIt()
    {
        var alias = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("m", access) { IsRef = true });

        AssertEmits("_ = ((h, m) switch { (var __e1, var __e2) => (__e1.Marks = MistFlags.With(__e1.Marks, __e2, true), true).Item2 });",
            Change(Target("property"), alias, On(true)));
    }

    [Fact]
    public void AnAwaitedValueIsStoredBeforeTheTargetIsRead()
    {
        AssertAwaits("""
            bool __e1 = await Later();
            MistFlags.Change(ref x, Probe.Access.Read, __e1);
            """, later => Change(Local("x"), Constant("Read"), later));
        AssertAwaits("""
            Holder __e1 = Load();
            Probe.Access __e2 = Wanted();
            bool __e3 = await Later();
            MistFlags.Change(ref __e1.Held, __e2, __e3);
            """, later => Change(Held(Call("Load", holder)), Call("Wanted", access), later));
        AssertAwaits("""
            Holder __e1 = Load();
            int __e2 = Next();
            Probe.Access __e3 = Wanted();
            bool __e4 = await Later();
            _ = (__e1[__e2] = MistFlags.With(__e1[__e2], __e3, __e4), __e4).Item2;
            """, later => Change(Item(Call("Load", holder), Call("Next", model.Type("Int32"))), Call("Wanted", access), later));
        AssertAwaits("""
            Holder __e1 = h;
            bool __e2 = await Later();
            _ = (__e1.Marks = MistFlags.With(__e1.Marks, Probe.Access.Read, __e2), __e2).Item2;
            """, later => Change(Target("property"), Constant("Read"), later));
    }

    [Fact]
    public void AnEmptySpreadInTheValueRunsAfterTheTargetsPartsAndBeforeTheTargetIsRead()
    {
        var plain = Call("On", Boolean);
        var none = new SpreadExpression(HandBuiltModel.Node(), Call("None", new TupleType([])), new TupleType([]));
        var spreading = new InvocationExpression(plain.Node, plain.Receiver, [], Boolean, plain.Method, []) { EmptySpreads = [new EmptySpread(0, none)] };
        const string spread = "((System.ValueTuple)(None())) is var";

        AssertEmits($"MistFlags.Change(ref h.Held, Probe.Access.Read, ({spread} __e1 ? On() : default!));", Change(Target("field"), Constant("Read"), spreading));
        AssertEmits($"_ = ((Load(), ({spread} __e2 ? On() : default!)) switch {{ (var __e1, var __e3) => (__e1.Marks = MistFlags.With(__e1.Marks, Probe.Access.Read, __e3), __e3).Item2 }});",
            Change(Marks(Call("Load", holder)), Constant("Read"), spreading));
    }

    [Fact]
    public void ALocationACallReturnsIsHeldAheadOfTheFlagAndTheValue()
    {
        var nothing = model.Type("Void");
        var at = new Method("At", access, [], new MemberModifiers { IsStatic = true, IsRef = true });
        var location = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), at), [], access, at, []);
        var after = new Method("After", Boolean, [new Parameter("done", nothing)], new MemberModifiers { IsStatic = true });
        var value = new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), after), [Call("Wipe", nothing)], Boolean, after, []);

        AssertEmits("""
            ref Probe.Access __e1 = ref At();
            Probe.Access __e2 = Wanted();
            Wipe();
            MistFlags.Change(ref __e1, __e2, After(Standard.Void.Instance));
            """, Change(location, Call("Wanted", access), value));
    }

    [Fact]
    public void ASuspendingAccessorIsAwaitedForItsOneReadAndItsOneWrite()
    {
        var target = Marks(Call("Load", holder));
        var property = Assert.IsType<PropertyResult>(target.Member).Property;
        var suspending = Call("Stored", access);
        property.Getter!.ExpressionBody = suspending;
        property.Setter!.ExpressionBody = new InvocationExpression(suspending.Node, suspending.Receiver, [], access, suspending.Method, []);
        holder.PropertiesList.Add(property);
        var unit = new CompilationUnit { SourcePath = "holder.mist" };
        unit.Types.Add(holder);
        model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        model.Model.TaskDrops.RecordDrop(suspending.Method!);

        AssertAwaits("""
            Holder __e1 = Load();
            bool __e2 = await Later();
            _ = (await __e1.__Set_Marks_0(MistFlags.With(await __e1.__Get_Marks_0(), Probe.Access.Read, __e2)), __e2).Item2;
            """, later => Change(target, Constant("Read"), later));
        Assert.False(AsyncMemberUses.Refused(model.Model, new DiagnosticBag()));
    }

    [Fact]
    public void TheHelpersAreWrittenOnlyForAChangeThatCallsThem()
    {
        FlagChanges.Reset();
        _ = Render(Change(Local("x"), Constant("Read"), On(true)));
        Assert.False(FlagChanges.Used());

        _ = Render(Change(Local("x"), Constant("Read"), On("on")));
        Assert.True(FlagChanges.Used());
    }

    private void AssertAwaits(string expected, Func<Expression, Expression> write)
    {
        var task = new ClassType("Task<>", "Standard", new Scope(null), null, null);
        task.TypeParametersList.Add(new TypeParameter("T", 0, task.Scope, task));
        _ = model.Model.RegisterType(task);
        var later = Call("Later", Boolean);
        model.Model.TaskDrops.RecordDrop(later.Method!);

        using var promotion = AsyncPromotion.Enter(model.Model);
        AssertEmits(expected, write(later));
    }

    private void AssertReached(string expected, Expression change)
    {
        var diagnostics = new DiagnosticBag();
        var copy = HandBuiltModel.Class("Copy");
        using var promotion = AsyncPromotion.Enter(model.Model);
        using var reach = UnsafeReach.Enter(copy, HandBuiltModel.Conversion(copy, holder, copy), "Out", diagnostics);

        Assert.Equal(expected, Render(change));
        AssertEmits($"_ = {expected};", change);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    private static void AssertEmits(string expected, Expression expression)
    {
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitStatement(new ExpressionStatement(expression), writer, diagnostics);

        Assert.Equal(expected.ReplaceLineEndings("\n"), writer.ToString().Trim().ReplaceLineEndings("\n"));
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    private static string Render(Expression expression)
    {
        BodyEmitter.ResetTemporaries();
        return BodyEmitter.Render(expression, new DiagnosticBag());
    }

    private CompoundAssignmentExpression Change(Expression target, Expression flags, Expression on)
    {
        var change = new FlagChangeExpression(HandBuiltModel.Node(), flags, on, access, Boolean);
        return new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.SetFlags, change, Boolean, null, IncrementForm.None) { ResultType = access };
    }

    private Expression Target(string target, Accessibility reach = Accessibility.Public)
    {
        var held = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("h", holder));
        var first = HandBuiltModel.Literal(model.Type("Int32"), 0L);
        return target switch
        {
            "local" => Local("x"),
            "writable ref" => new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("x", access) { IsRef = true }),
            "field" => Held(held),
            "element" => new IndexExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("items", f.Array(access))), first, access),
            "property" => Marks(held, reach),
            _ => Item(held, first, reach),
        };
    }

    private MemberAccessExpression Held(Expression receiver)
    {
        var field = new Field("Held", access, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = holder };
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, access, member: new FieldResult(field, holder, []));
    }

    private MemberAccessExpression Marks(Expression receiver, Accessibility reach = Accessibility.Public)
    {
        var property = new Property("Marks", access, DeclarationFragments.Public) { DeclaringType = holder, Getter = Accessor(reach), Setter = Accessor(reach) };
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, property.Name, access, member: new PropertyResult(property, holder, []));
    }

    private IndexExpression Item(Expression receiver, Expression index, Accessibility reach = Accessibility.Public)
    {
        var indexer = new Indexer(access, [new Parameter("at", model.Type("Int32"))], DeclarationFragments.Public) { DeclaringType = holder, Getter = Accessor(reach), Setter = Accessor(reach) };
        return new IndexExpression(HandBuiltModel.Node(), receiver, index, access) { Indexer = indexer };
    }

    private static PropertyAccessor Accessor(Accessibility reach)
    {
        return new PropertyAccessor { Accessibility = reach, Body = reach == Accessibility.Private ? HandBuiltModel.Block() : null };
    }

    private LiteralExpression On(bool on)
    {
        return HandBuiltModel.Literal(Boolean, on);
    }

    private LocalReferenceExpression On(string name)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, Boolean));
    }

    private MemberAccessExpression Constant(string name)
    {
        var member = new EnumMember(name, false, HandBuiltModel.Literal(model.Type("Int32"), 1L));
        return new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), access), name, access, member: new EnumMemberResult(member, access));
    }

    private static InvocationExpression Call(string name, IMistType result)
    {
        var method = new Method(name, result, [], new MemberModifiers { IsStatic = true });
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [], result, method, []);
    }

    private LocalReferenceExpression Local(string name)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, access));
    }
}