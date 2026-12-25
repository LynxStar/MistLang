using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ReplacementLifetimeCallableEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConstructorRefWritesShareTheCallersLocation(bool projected)
    {
        var (slot, id) = Storage();
        var node = HandBuiltModel.Node();
        var argument = projected ? (Expression)Id(Ref(slot), id) : Ref(slot);
        var parameter = RefParameter(argument);
        var constructor = new Constructor(f.Box.Name, f.Box, [parameter], default)
        {
            DeclaringType = f.Box,
            Body = StoreZero(projected, parameter, id),
        };
        f.Box.ConstructorsList.Add(constructor);
        var creation = new NewExpression(node, f.Box, [argument], constructor, [], [argument.Type]);
        var caller = HandBuiltModel.Block(Declare(f.Local("writer", f.Box), creation));
        f.Sink.MethodsList.Add(f.Function("Run", caller));

        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        ConstructorEmitter.Emit(constructor, f.Box, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Matches(@"new Probe\.Box\(MistConstruction\.Begin\(out var (__e\d+)\), ref MistConstruction\.ReferenceArgument\(.*?, \1, 0\)\)", Emitted(caller));
        AssertStatefulStore(projected, writer.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LocalFunctionRefWritesShareTheCallersLocation(bool projected)
    {
        var (slot, id) = Storage();
        var node = HandBuiltModel.Node();
        var argument = projected ? (Expression)Id(Ref(slot), id) : Ref(slot);
        var parameter = RefParameter(argument);
        var function = new Method("Store", f.Void, [parameter], default)
        {
            DeclarationNode = new LocalFunctionDeclarationNode { ReturnType = new TypeReferenceNode() },
            Body = StoreZero(projected, parameter, id),
        };
        var local = new LocalFunctionStatement(function, [Ref(parameter).Local]);
        var call = new InvocationExpression(node, new MethodReferenceExpression(node, function), [argument], f.Void, function, [argument.Type]);
        var caller = HandBuiltModel.Block(local, Run(call));
        f.Sink.MethodsList.Add(f.Function("Run", caller));

        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        var emitted = Emitted(caller);

        Assert.Matches(@"ǀconstruction_Store\(MistConstruction\.Begin\(out var (__e\d+)\), ref MistConstruction\.ReferenceArgument\(.*?, \1, 0\)\)", emitted);
        AssertStatefulStore(projected, emitted);
    }

    [Fact]
    public void AReadonlyMethodArgumentCarriesTheSelectedArrayElementsState()
    {
        var (slot, _) = Storage();
        var input = ReadonlyParameter(slot.Type);
        var reader = f.Function("Read", HandBuiltModel.Block(Declare(f.Local("copy", slot.Type), Ref(input))), input);
        f.Sink.MethodsList.Add(reader);
        var next = new Method("Next", f.Int32, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var array = f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Array<,>"), [slot.Type]);
        var element = new IndexExpression(HandBuiltModel.Node(), Ref(f.Local("items", array)), f.Call(next), slot.Type);
        var caller = HandBuiltModel.Block(Run(f.Call(reader, element)));
        f.Sink.MethodsList.Add(f.Function("Run", caller));

        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        var emitted = Emitted(caller);

        Assert.Matches(@"Read\(MistConstruction\.Begin\(out var (__e\d+)\), in MistConstruction\.ReadonlyReferenceArgument\(MistConstruction\.AsReadonly\(MistConstruction\.Element\(items, .*?Sink\.Next\(\)\)\), \1, 0\), ref \1\.Fallback\(0\)\)", emitted);
        Assert.Equal(1, emitted.Split("Next()", StringSplitOptions.None).Length - 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReadonlyFieldArgumentSelectsTheReceiverOnce(bool constructing)
    {
        var (slot, _) = Storage();
        var field = new Field("Item", slot.Type, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = true }) { DeclaringType = f.Box };
        f.Box.FieldsList.Add(field);
        var input = ReadonlyParameter(slot.Type);
        var body = HandBuiltModel.Block(Declare(f.Local("copy", slot.Type), Ref(input)));
        var select = new Method("Select", f.Box, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var argument = Id(f.Call(select), field);
        var node = HandBuiltModel.Node();
        Block caller;
        if(constructing)
        {
            var constructor = new Constructor(f.Box.Name, f.Box, [input], default) { DeclaringType = f.Box, Body = body };
            f.Box.ConstructorsList.Add(constructor);
            caller = HandBuiltModel.Block(Declare(f.Local("result", f.Box), new NewExpression(node, f.Box, [argument], constructor, [], [input.Type])));
        }
        else
        {
            var read = f.Function("Read", body, input);
            f.Sink.MethodsList.Add(read);
            caller = HandBuiltModel.Block(Run(f.Call(read, argument)));
        }

        f.Sink.MethodsList.Add(f.Function("Run", caller));
        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        var emitted = Emitted(caller);

        Assert.Matches(@"in MistConstruction\.ReadonlyReferenceArgument\(\(.*?Sink\.Select\(\) is var (__e\d+) \? MistConstruction\.LocateReadonly\(in \1\.Item, ref \1\.ǀconstructed_\w+ǀItem\)", emitted);
        Assert.Equal(1, emitted.Split("Select()", StringSplitOptions.None).Length - 1);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AReadonlyFieldAliasPairsThePayloadAndStateOfTheSelectedReceiver(bool rebind, bool unitArgument)
    {
        var (slot, _) = Storage();
        var field = new Field("Item", slot.Type, OwnershipKind.Unrestricted, default) { DeclaringType = f.Box };
        f.Box.FieldsList.Add(field);
        var parameters = unitArgument ? new List<Parameter> { new("marker", f.Void) } : [];
        var select = new Method("Select", f.Box, parameters, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var mark = new Method("Mark", f.Void, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var source = Id(unitArgument ? f.Call(select, f.Call(mark)) : f.Call(select), field);
        var alias = new LocalVariable("alias", slot.Type) { IsRef = true, IsReadonly = true };
        var caller = rebind
            ? HandBuiltModel.Block(Declare(alias, Ref(slot)), new RefRebindStatement(source.Node, Ref(alias), source))
            : HandBuiltModel.Block(Declare(alias, source));

        using var construction = ConstructionLowering.Enter();
        var emitted = Emitted(caller);

        Assert.Matches(@"alias = ref MistConstruction\.ReturnLocation\((__e\d+), \(.*?Sink\.Select\([^)]*\) is var (__e\d+) \? MistConstruction\.LocateReadonly\(in \2\.Item, ref \2\.ǀconstructed_\w+ǀItem\) : default\)\);\s*.*? = ref \1\.ResultReference;", emitted);
        Assert.Equal(1, emitted.Split("Select(", StringSplitOptions.None).Length - 1);
        Assert.Equal(unitArgument ? 1 : 0, emitted.Split("Mark()", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public void AReadonlyLocationSharesScopedStateWithoutRetainingItsReference()
    {
        var writer = new CSharpWriter();
        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.Emit(writer);

        var emitted = writer.ToString();
        Assert.Contains("ReadonlyLocation<T>(in T value, State constructed)", emitted, StringComparison.Ordinal);
        Assert.Contains("LocateReadonly<T>(in T value, scoped ref State constructed) => new(in value, State.Share(ref constructed));", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAbsorbedBaseInitializerReceivesTheForwardedLocation()
    {
        var (slot, id) = Storage();
        var parent = HandBuiltModel.Struct("Parent");
        var child = HandBuiltModel.Struct("Child");
        child.BaseType = parent;
        var input = RefParameter(Ref(slot));
        var target = new Constructor(parent.Name, parent, [input], default)
        {
            DeclaringType = parent,
            Body = StoreZero(projected: false, input, id),
        };
        var forwarded = RefParameter(Ref(slot));
        var outer = new Constructor(child.Name, child, [forwarded], default)
        {
            DeclaringType = child,
            Body = HandBuiltModel.Block(),
            ChainKind = ConstructorChainKind.Base,
            ChainedConstructor = target,
            ChainParameterTypes = [forwarded.Type],
        };
        outer.ChainArgumentsList.Add(Ref(forwarded));
        parent.ConstructorsList.Add(target);
        child.ConstructorsList.Add(outer);

        using var construction = ConstructionLowering.Enter();
        var names = new Dictionary<StructType, string> { [parent] = "InitParent" };
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var emittedMember = false;
        ConstructorEmitter.Emit(outer, child, writer, diagnostics, names);
        StructInitEmitter.EmitFor(new AbsorbedAncestor(parent, parent), names, writer, diagnostics, ref emittedMember);
        var emitted = writer.ToString();

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Matches(@"InitParent\(MistConstruction\.Begin\(out var (__e\d+)\), ref MistConstruction\.ReferenceArgument\(ref item, ref ǀconstructionCall\.Fallback\(0\), \1, 0\)\)", emitted);
        Assert.Contains("private void InitParent(MistConstruction.Call ǀconstructionCall, ref Probe.Counted item)", emitted);
        AssertStatefulStore(projected: false, emitted);
    }

    private (Field Slot, Field Id) Storage()
    {
        var resource = HandBuiltModel.Struct("Counted");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        resource.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = resource });
        var id = new Field("Id", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = resource };
        resource.FieldsList.Add(id);
        var slot = new Field("Slot", resource, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        f.Sink.FieldsList.Add(slot);
        f.AddSourceTypes(resource, f.Sink, f.Box);
        return (slot, id);
    }

    private static Parameter RefParameter(Expression value)
    {
        return new Parameter("item", value.Type, new ParameterModifier { IsRef = true, Direction = ByRefDirection.Ref });
    }

    private static Parameter ReadonlyParameter(IMistType type)
    {
        return new Parameter("item", type, new ParameterModifier { IsReadonly = true, IsRef = true, Direction = ByRefDirection.In });
    }

    private static MemberAccessExpression Id(Expression receiver, Field id)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, id.Name, id.Type, member: new FieldResult(id, receiver.Type, []));
    }

    private Block StoreZero(bool projected, Parameter parameter, Field id)
    {
        var target = projected ? (Expression)Ref(parameter) : Id(Ref(parameter), id);
        var node = HandBuiltModel.Node();
        return HandBuiltModel.Block(Run(new AssignmentExpression(node, target, HandBuiltModel.Literal(f.Int32, 0), f.Int32)));
    }

    private static void AssertStatefulStore(bool projected, string emitted)
    {
        var access = projected ? "ProjectedArgument" : "RefArgument";
        var location = projected
            ? @"MistConstruction\.Locate\(ref item, ref \1\)"
            : @"MistConstruction\.Project<Probe\.Counted, int>\(MistConstruction\.Locate\(ref item, ref \1\), ""Probe\.Counted\.Id"", .*?\)";
        Assert.Matches($@"var (ǀconstructed___e\d+) = ǀconstructionCall\.{access}\(0\);\s*_ = MistConstruction\.Assign\({location}, MistConstruction\.Read<int>\(0, false\)", emitted);
    }
}