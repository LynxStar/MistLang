using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnsafeReachPromotedAccessorTests
{
    private readonly LifetimeFragments f = new();
    private readonly ClassType source = HandBuiltModel.Class("Source");
    private readonly ClassType copy = HandBuiltModel.Class("Copy");

    [Theory]
    [InlineData(false, false, false, "await __Out_Probe_Source_Get_Slow_7(@this)", "Task<int> __Out_Probe_Source_Get_Slow_7(Source __target);")]
    [InlineData(false, true, false, "await __Out_Probe_Source_Set_Slow_7(@this, 4)", "Task<int> __Out_Probe_Source_Set_Slow_7(Source __target, int value);")]
    [InlineData(true, false, false, "await __Out_Probe_Source_Get_Item_7(@this, 3)", "Task<int> __Out_Probe_Source_Get_Item_7(Source __target, int i);")]
    [InlineData(true, true, false, "await __Out_Probe_Source_Set_Item_7(@this, 3, 4)", "Task<int> __Out_Probe_Source_Set_Item_7(Source __target, int i, int value);")]
    [InlineData(false, false, true, "await __Out_Probe_Source_Get_Slow_7(null)", "Task<int> __Out_Probe_Source_Get_Slow_7(Source? __target);")]
    [InlineData(false, true, true, "await __Out_Probe_Source_Set_Slow_7(null, 4)", "Task<int> __Out_Probe_Source_Set_Slow_7(Source? __target, int value);")]
    public void APrivateAccessorThatAwaitsIsCalledThroughAnUnsafeAccessor(bool indexed, bool writes, bool isStatic, string call, string declaration)
    {
        Expression target = indexed ? Item(Accessibility.Private) : Slow(Accessibility.Private, isStatic: isStatic);

        var (emitted, declared) = Emit(writes ? Write(target, Literal(4)) : target);

        Assert.Equal(call, emitted);
        Assert.Contains(declaration, declared, StringComparison.Ordinal);
        Assert.Contains($"UnsafeAccessorKind.{(isStatic ? "StaticMethod" : "Method")}, Name = \"__{(writes ? "Set" : "Get")}_{(indexed ? "Item" : "Slow")}_7\")]", declared, StringComparison.Ordinal);
    }

    [Fact]
    public void AReachableAccessorThatAwaitsIsCalledDirectly()
    {
        var (emitted, declared) = Emit(Slow(Accessibility.Public));

        Assert.Equal("await @this.__Get_Slow_7()", emitted);
        Assert.Equal("", declared);
    }

    [Fact]
    public void APrivateStructAccessorThatAwaitsTakesItsReceiverAsAnArgument()
    {
        var point = HandBuiltModel.Struct("Point");
        var property = Property(point, Accessibility.Private, setterAwaits: true);
        var receiver = LifetimeFragments.Ref(new LocalVariable("p", point));
        var read = new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Slow", f.Int32, member: new PropertyResult(property, point, []));

        var (emitted, declared) = Emit(read);

        Assert.Equal("await __Out_Probe_Point_Get_Slow_7(default, p)", emitted);
        Assert.Contains("Task<int> __Out_Probe_Point_Get_Slow_7(Point __target, Point @this);", declared, StringComparison.Ordinal);
    }

    [Fact]
    public void APrivateSetterBesideAGetterThatAwaitsIsStillReachedThroughItsOwnAccessor()
    {
        var (emitted, declared) = Emit(Write(Slow(Accessibility.Private, setterAwaits: false), Literal(4)));

        Assert.Equal("__Out_Assigned(@this, (object?)null, (int)(4), (__t, __k, __v) => __Out_Probe_Source_set_Slow(__t, __v))", emitted);
        Assert.Contains("Name = \"set_Slow\")]", declared, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false, "<object?, object?, int>((object?)null, null, await __Out_Probe_Source_Get_Slow_7(@this), (__t, __k, __v) => __Out_Probe_Source_count(@this) = __v)")]
    [InlineData(true, false, "<Source, object?, int>(other, null, await __Out_Probe_Source_Get_Slow_7(@this), (__t, __k, __v) => __Out_Probe_Source_count(__t) = __v)")]
    [InlineData(false, true, "<object?, object?, int>((object?)null, null, (int)(__Out_Probe_Source_count(@this) + (await __Out_Probe_Source_Get_Slow_7(@this))), (__t, __k, __v) => __Out_Probe_Source_count(@this) = __v)")]
    public void AValueReadThroughAnAccessorThatAwaitsIsStoredAfterItArrives(bool throughOther, bool compound, string stored)
    {
        var count = new Field("count", f.Int32, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Private }) { DeclaringType = source };
        Expression target = throughOther
            ? new MemberAccessExpression(HandBuiltModel.Node(), LifetimeFragments.Ref(new LocalVariable("other", source)), "count", f.Int32, member: new FieldResult(count, source, []))
            : LifetimeFragments.Ref(count);
        var value = Slow(Accessibility.Private);

        var (emitted, _) = Emit(compound
            ? new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, value, f.Int32, null, IncrementForm.None)
            : Write(target, value));

        Assert.Equal("__Out_Assigned" + stored, emitted);
    }

    private (string Emitted, string Declared) Emit(Expression expression)
    {
        var unit = new CompilationUnit { SourcePath = "copy.mist" };
        unit.Types.AddRange([source, copy]);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        _ = f.Model.Model.RegisterType(((ConstructedType)f.Task).Definition);
        f.Model.Model.TaskDrops.RecordDrop(f.Risky);
        BodyEmitter.ResetTemporaries();
        var diagnostics = new DiagnosticBag();
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var reach = UnsafeReach.Enter(copy, HandBuiltModel.Conversion(copy, source, copy), "Out", diagnostics);
        using var receiver = ReceiverSpelling.Enter(source, qualifiesEveryMember: true);
        var emitted = BodyEmitter.Render(expression, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return (emitted, string.Join("\n", reach.Declarations.SelectMany(lines => lines)));
    }

    private PropertyReferenceExpression Slow(Accessibility accessibility, bool isStatic = false, bool setterAwaits = true)
    {
        return new PropertyReferenceExpression(HandBuiltModel.Node(), Property(source, accessibility, setterAwaits, isStatic));
    }

    private Property Property(MemberType owner, Accessibility accessibility, bool setterAwaits, bool isStatic = false)
    {
        var property = new Property("Slow", f.Int32, new MemberModifiers { Accessibility = accessibility, IsStatic = isStatic })
        {
            DeclaringType = owner,
            DeclarationNode = HandBuiltModel.Node(7),
            Getter = Awaiting(),
            Setter = setterAwaits ? Awaiting() : new PropertyAccessor { Body = HandBuiltModel.Block() },
        };
        owner.PropertiesList.Add(property);
        if(owner is StructType)
        {
            source.NestedTypes.Add(owner);
        }

        return property;
    }

    private IndexExpression Item(Accessibility accessibility)
    {
        var indexer = new Indexer(f.Int32, [new Parameter("i", f.Int32)], new MemberModifiers { Accessibility = accessibility })
        {
            DeclaringType = source,
            DeclarationNode = HandBuiltModel.Node(7),
            Getter = Awaiting(),
            Setter = Awaiting(),
        };
        source.IndexersList.Add(indexer);
        return new IndexExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), source), Literal(3), f.Int32) { Indexer = indexer };
    }

    private PropertyAccessor Awaiting()
    {
        return new PropertyAccessor { Body = HandBuiltModel.Block(LifetimeFragments.Run(f.Call(f.Risky))) };
    }

    private AssignmentExpression Write(Expression target, Expression value)
    {
        return new AssignmentExpression(HandBuiltModel.Node(), target, value, f.Int32);
    }

    private LiteralExpression Literal(long value)
    {
        return HandBuiltModel.Literal(f.Int32, value);
    }
}