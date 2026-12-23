using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnsafeReachPromotedConstructionTests
{
    private readonly LifetimeFragments f = new();
    private readonly ClassType source = HandBuiltModel.Class("Source");
    private readonly ClassType copy = HandBuiltModel.Class("Copy");

    [Fact]
    public void AnInitializerValueThatAwaitsIsPassedToTheWriteRatherThanAwaitedInsideIt()
    {
        var (emitted, declared) = Emit(Creation(source, Entry(source, "count", f.Call(f.Risky))));

        Assert.Equal("__Out_Written<Source, int>(new Source(), await Risky(), "
            + "(__initialized0, __v) => { __Out_Probe_Source_count(__initialized0) = __v; return __initialized0; })", Unqualified(emitted));
        Assert.Contains("private static __TTarget __Out_Written<__TTarget, __T>(", declared, StringComparison.Ordinal);
    }

    [Fact]
    public void AnInitializerValueReadThroughAnAccessorThatAwaitsIsPassedToTheWrite()
    {
        var slow = new Property("Slow", f.Int32, new MemberModifiers { Accessibility = Accessibility.Private })
        {
            DeclaringType = source,
            DeclarationNode = HandBuiltModel.Node(7),
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(LifetimeFragments.Run(f.Call(f.Risky))) },
        };
        source.PropertiesList.Add(slow);

        var (emitted, _) = Emit(Creation(source, Entry(source, "count", new PropertyReferenceExpression(HandBuiltModel.Node(), slow))));

        Assert.StartsWith("__Out_Written<Source, int>(new Source(), await __Out_Probe_Source_Get_Slow_7(@this), (__initialized0, __v) =>", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryEntryBesideOneThatAwaitsIsWrittenBeforeTheNextValueIsRead()
    {
        var (emitted, _) = Emit(Creation(source,
            Entry(source, "first", HandBuiltModel.Literal(f.Int32, 1L)),
            Entry(source, "second", f.Call(f.Risky))));

        Assert.Equal("__Out_Written<Source, int>(__Out_Written<Source, int>(new Source(), "
            + "1, (__initialized0, __v) => { __Out_Probe_Source_first(__initialized0) = __v; return __initialized0; }), "
            + "await Risky(), (__initialized0, __v) => { __Out_Probe_Source_second(__initialized0) = __v; return __initialized0; })", Unqualified(emitted));
    }

    [Theory]
    [InlineData(true, "await __Out_Probe_Source_new(null, 4)", "Task<Source> __Out_Probe_Source_new(Source? __target, int seed);")]
    [InlineData(false, "await __Out_Probe_Source_new(null)", "Task<Source> __Out_Probe_Source_new(Source? __target, int seed);")]
    public void APrivateConstructorThatAwaitsIsCalledThroughAnUnsafeAccessor(bool passesSeed, string call, string declaration)
    {
        var (emitted, declared) = Emit(Awaiting(Accessibility.Private, passesSeed));

        Assert.Equal(call, emitted);
        Assert.Contains(declaration, declared, StringComparison.Ordinal);
        Assert.Contains("UnsafeAccessorKind.StaticMethod, Name = \"__Create_Source_9\")]", declared, StringComparison.Ordinal);
    }

    [Fact]
    public void AReachableConstructorThatAwaitsIsCalledDirectly()
    {
        var (emitted, declared) = Emit(Awaiting(Accessibility.Public, passesSeed: true));

        Assert.EndsWith("Source.__Create_Source_9(4)", emitted, StringComparison.Ordinal);
        Assert.Equal("", declared);
    }

    [Theory]
    [InlineData(Accessibility.Public, true, "Source.__Create_Source_9(3, 4)")]
    [InlineData(Accessibility.Public, false, "Source.__Create_Source_9(3)")]
    [InlineData(Accessibility.Private, true, "_new(null, 3, 4)")]
    [InlineData(Accessibility.Private, false, "_new(null, 3)")]
    public void AConstructorThatAwaitsIsHandedTheSlotsOfTheTypeItCreates(Accessibility accessibility, bool passesSeed, string call)
    {
        var slots = new HandBuiltSlots();
        _ = HandBuiltSlots.Generic(source, "N", slots.Int);
        using var routes = SlotRoutes.Enter(source.TypeParametersList);

        var (emitted, _) = Emit(Awaiting(accessibility, passesSeed, slots.Closed(source, slots.Literal(3))));

        Assert.EndsWith(call, emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void TheAccessorOfAConstructorThatAwaitsDeclaresTheSlotsItsFactoryTakes()
    {
        var slots = new HandBuiltSlots();
        _ = HandBuiltSlots.Generic(source, "N", slots.Int);
        using var routes = SlotRoutes.Enter(source.TypeParametersList);
        var accessors = new UnsafeAccessors(copy, "Out", new DiagnosticBag());

        _ = accessors.Factory(Awaiting(Accessibility.Private, passesSeed: true).Constructor!, source, slots.Closed(source, slots.Literal(3)));

        Assert.EndsWith("__target, int __N, int seed);", Assert.Single(accessors.Holders).Members[1], StringComparison.Ordinal);
    }

    [Fact]
    public void AConstructorOfAGenericClassThatAwaitsIsNamedWithoutItsTypeParameters()
    {
        var constructor = new Constructor("Box<>", HandBuiltModel.Class("Box"), [], default) { DeclarationNode = HandBuiltModel.Node(9) };

        Assert.Equal("__Create_Box_9", AsyncConstruction.Factory(constructor));
    }

    private NewExpression Awaiting(Accessibility accessibility, bool passesSeed, IMistType? created = null)
    {
        var constructor = new Constructor("Source", source, [new Parameter("seed", f.Int32)], new MemberModifiers { Accessibility = accessibility })
        {
            DeclaringType = source,
            DeclarationNode = HandBuiltModel.Node(9),
            Body = HandBuiltModel.Block(LifetimeFragments.Run(f.Call(f.Risky))),
        };
        source.ConstructorsList.Add(constructor);
        return new NewExpression(HandBuiltModel.Node(), created ?? source, passesSeed ? [HandBuiltModel.Literal(f.Int32, 4L)] : [], constructor, [], passesSeed ? [f.Int32] : []);
    }

    private static NewExpression Creation(MemberType created, params ObjectInitializerAssignment[] entries)
    {
        return new NewExpression(HandBuiltModel.Node(), created, [], null, entries, []);
    }

    private ObjectInitializerAssignment Entry(MemberType created, string name, Expression value)
    {
        var field = new Field(name, f.Int32, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Private }) { DeclaringType = created };
        return new ObjectInitializerAssignment(HandBuiltModel.Node(), name, value, f.Int32, member: new FieldResult(field, created, []));
    }

    private string Unqualified(string emitted)
    {
        return emitted.Replace($"{TypeNameEmitter.Emit(f.Risky.DeclaringType!)}.", "", StringComparison.Ordinal);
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
}