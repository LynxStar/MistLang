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
using static Mist.Tests.Helpers.DeclarationFragments;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend;

internal sealed class UnionSpecializationDeclarations
{
    private readonly HandBuiltModel built = new();
    private readonly MistAssembly assembly;
    private readonly StructType integer = new("Int32", "Standard", null, null, null);
    private readonly Dictionary<string, ClassType> definitions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ConstructedType> emissionInputs = new(StringComparer.Ordinal);
    private MemberType Text => built.Type("String");
    private MemberType Void => built.Type("Void");

    public UnionSpecializationDeclarations()
    {
        assembly = built.Model.AddSelfAssembly("Probe");
        assembly.CompilationUnits.Add(Unit);

        var pair = Declare("Pair<,>", "T", "R");
        var t = pair.TypeParametersList[0];
        var r = pair.TypeParametersList[1];
        var held = AddField(pair, "Held", Union(t, r));
        var cell = Declare("Cell<>", "V");
        _ = AddField(pair, "Boxed", Close(cell, held.Type));
        var reverse = Close(pair, r, t);
        _ = AddMethod(pair, "Flip", reverse, [], Returning(new NewExpression(Node(), reverse,
            [new FieldReferenceExpression(Node(), held)], null, [], [held.Type])));
        _ = Close(pair, integer, Text);
        _ = Close(pair, integer, integer);

        var slot = OptionalType("Slot<>");
        _ = Close(slot, integer);
        _ = Close(slot, Text);
        _ = OptionalType("Unused<>");
        _ = Close(OptionalType("ValueSlot<>", TypeParameterConstraintKind.Struct), integer);
        var lease = Declare("LeaseSlot<>", "K").TypeParametersList[0];
        lease.ProjectedOwnership = OwnershipKind.Borrowed;
        lease.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        _ = AddField((ClassType)lease.DeclaringType!, "Item", Optional(QualifiedType.Create(lease, OwnershipKind.Borrowed)));
        _ = Close(OptionalType("RefSlot<>", TypeParameterConstraintKind.Class), Text);

        AddGenericCalls(slot);
        AddOverloads();
        AddPacks(slot);
        AddDispatch();
    }

    public CompilationUnit Unit { get; } = new() { SourcePath = "specializations.mist" };

    public ClassType Definition(string name)
    {
        return definitions[name];
    }

    public IDisposable Enter()
    {
        var diagnostics = new DiagnosticBag();
        var scope = UnionSpecialization.Enter(built.Model, diagnostics);
        try
        {
            Assert.Empty(diagnostics.ToImmutableArray());
            return scope;
        }
        catch
        {
            scope.Dispose();
            throw;
        }
    }

    public string EmitInstance(string display)
    {
        using var registry = Enter();
        using var names = OverloadNames.Enter(built.Model);
        var instance = emissionInputs[display];
        using var specializing = TypeEmitter.Specializing(instance);
        return Emit((MemberType)instance.Definition);
    }

    public string EmitType(string name)
    {
        using var registry = Enter();
        using var names = OverloadNames.Enter(built.Model);
        return Emit(Definition(name));
    }

    public static string EmitReversedPair()
    {
        var pair = Class("Pair<,>");
        pair.Modifiers = Public;
        _ = Parameter(pair, pair.Scope, "T");
        _ = Parameter(pair, pair.Scope, "R");
        var built = new HandBuiltModel();
        var instance = new ConstructedType(pair, [built.Type("String"), built.Type("Int32")]);
        using var specializing = TypeEmitter.Specializing(instance);
        return Emit(pair);
    }

    private void AddGenericCalls(ClassType slot)
    {
        var api = Declare("Api");
        var t = new TypeParameter("T", 0, api.Scope, null);
        var r = new TypeParameter("R", 1, api.Scope, null);
        var pick = AddMethod(api, "Pick", integer, [new Parameter("value", Union(t, r))], isStatic: true);
        AddParameters(pick, t, r);
        var k = new TypeParameter("T", 0, api.Scope, null);
        var useSlot = AddMethod(api, "UseSlot", integer, [new Parameter("slot", Close(slot, k))], isStatic: true);
        AddParameters(useSlot, k);
        var pack = new TypeParameter("T", 0, api.Scope, null) { PackKind = TypePackKind.Bracketed, PackLength = 2 };
        var maybe = AddMethod(api, "Maybe", integer, [new Parameter("first", Optional(pack.ElementAt(0)))], isStatic: true);
        AddParameters(maybe, pack);

        var caller = Declare("Caller<>", "K");
        var key = caller.TypeParametersList[0];
        _ = Close(caller, new StructType("Int64", "Standard", null, null, null));
        built.Model.GenericCalls.Record(pick, [built.Type("Boolean"), integer]);
        built.Model.GenericCalls.Record(pick, [key, Text]);
        built.Model.GenericCalls.Record(useSlot, [integer]);
        built.Model.GenericCalls.Record(maybe, [Pack(integer, Text)]);
    }

    private void AddDispatch()
    {
        var contract = new AbstractType("IRun", "Probe", null, null, null) { Assembly = assembly, Modifiers = Public };
        _ = built.Model.RegisterType(contract);
        Unit.Types.Add(contract);
        var slot = runs(contract, "Run", null);
        var fallback = runs(contract, "Fallback", Returning(Literal(integer, 0L)));

        _ = runs(implementing("Runner"), "Run", Returning(Literal(integer, 1L)));

        var overriding = implementing("Overriding");
        _ = runs(overriding, "Run", Returning(Literal(integer, 1L)));
        _ = runs(overriding, "Fallback", Returning(Literal(integer, 2L)));

        _ = runs(implementing("Qualified"), "Run", Returning(Literal(integer, 1L)), closing: contract);

        var mapped = Declare("Mapped");
        var go = runs(mapped, "Go", Returning(Literal(integer, 1L)));
        mapped.ConformancesList.Add(new ConformanceDeclaration(mapped, contract, "Probe", [new MethodMapping(go, slot, contract)], [], Node()));

        built.Model.GenericCalls.Record(slot, [integer]);
        built.Model.GenericCalls.Record(fallback, [integer]);

        ClassType implementing(string name)
        {
            var type = Declare(name);
            type.BaseAbstractTypes.Add(contract);
            return type;
        }

        Method runs(MemberType owner, string name, Block? body, IMistType? closing = null)
        {
            var parameter = new TypeParameter("T", 0, owner.Scope, null);
            var method = new Method(name, integer, [new Parameter("value", Union(parameter, Text))], Public)
            {
                DeclaringType = owner,
                Body = body,
                ImplementedClosing = closing,
            };
            AddParameters(method, parameter);
            owner.MethodsList.Add(method);
            return method;
        }
    }

    private void AddOverloads()
    {
        var lifted = OptionalType("Lifted<>");
        var key = lifted.TypeParametersList[0];
        var keyOverload = Take(lifted, "key", Optional(key));
        var numberOverload = Take(lifted, "number", Optional(integer));
        var intLifted = Close(lifted, integer);
        SelectForEmission(intLifted);
        SelectForEmission(Close(lifted, Text));

        var derived = Declare("Derived<>", "K");
        var derivedKey = derived.TypeParametersList[0];
        derived.BaseType = Close(lifted, derivedKey);
        var optionalKey = Optional(derivedKey);
        _ = AddMethod(derived, "Both", integer, [new Parameter("key", optionalKey)],
            Returning(Call(new ThisExpression(Node(), Close(derived, derivedKey)), keyOverload, Reference("key", optionalKey))));
        SelectForEmission(Close(derived, integer));

        var via = Declare("Via<>", "K");
        var derivedReceiver = Close(derived, via.TypeParametersList[0]);
        _ = AddMethod(via, "Go", integer, [new Parameter("derived", derivedReceiver)],
            Returning(Call(Reference("derived", derivedReceiver), numberOverload, Literal(integer, 3L))));
        SelectForEmission(Close(via, integer));

        var filler = OptionalType("Filler<>");
        var slot = new AbstractType("ITaker<>", "Probe", null, null, null) { Assembly = assembly, Modifiers = Public };
        var slotKey = new TypeParameter("K", 0, slot.Scope, slot);
        slot.TypeParametersList.Add(slotKey);
        _ = AddMethod(slot, "Take", integer, [new Parameter("key", Optional(slotKey))]);
        var fillerKey = filler.TypeParametersList[0];
        filler.BaseAbstractTypes.Add(Close(slot, fillerKey));
        _ = Take(filler, "key", Optional(fillerKey));
        _ = Take(filler, "number", Optional(integer));
        SelectForEmission(Close(filler, integer));

        var chooser = Declare("Chooser");
        var chosen = new LocalVariable("lifted", intLifted);
        var numberGroup = MethodGroup(new LocalReferenceExpression(Node(), chosen), numberOverload, Optional(integer));
        _ = AddMethod(chooser, "Go", integer, [], Block(
            new LocalDeclarationStatement(chosen, new NewExpression(Node(), intLifted, [], null, [], [])), numberGroup,
            new ReturnStatement(Literal(integer, 0L), integer)));

        AddConstrainedCall("Constrained", intLifted, numberOverload);
        AddConstrainedCall("DerivedConstraint", Close(derived, integer), numberOverload);
        AddConstrainedCall("NonCollidingConstraint", Close(lifted, Text), numberOverload);
        AddConstrainedCall("TransitiveConstraint", intLifted, numberOverload, transitive: true);
        var optionalReceiver = Declare("OptionalReceiver");
        var optionalLifted = Optional(intLifted);
        var optionalResult = Optional(integer);
        var optionalCall = Call(Reference("item", optionalLifted), numberOverload, Literal(integer, 3L), optionalResult, conditional: true);
        _ = AddMethod(optionalReceiver, "Use", optionalResult, [new Parameter("item", optionalLifted)], Returning(optionalCall), isStatic: true);

        var valued = Declare("Valued<>", "K");
        var ownKey = valued.TypeParametersList[0];
        var ownLifted = Close(lifted, ownKey);
        var keyGroup = MethodGroup(Reference("lifted", ownLifted), keyOverload, Optional(ownKey));
        _ = AddMethod(valued, "Go", integer, [new Parameter("lifted", ownLifted), new Parameter("key", Optional(ownKey))],
            Block(keyGroup, new ReturnStatement(Literal(integer, 0L), integer)));
        SelectForEmission(Close(valued, integer));
    }

    private void AddConstrainedCall(
        string name, ConstructedType constraint, Method selected, bool transitive = false)
    {
        var owner = Declare(name);
        var receiver = new TypeParameter("X", 0, owner.Scope, null);
        var bound = transitive ? new TypeParameter("Y", 1, owner.Scope, null) : receiver;
        bound.ConstraintsList.Add(new TypeConstraint(constraint));
        if(transitive)
        {
            receiver.ConstraintsList.Add(new TypeConstraint(bound));
        }

        var call = Call(Reference("item", receiver), selected, Literal(integer, 3L));
        var method = AddMethod(owner, "Use", integer, [new Parameter("item", receiver)], Returning(call), isStatic: true);
        AddParameters(method, transitive ? [receiver, bound] : [receiver]);
    }

    private void AddPacks(ClassType slot)
    {
        var duo = Declare("Duo<>");
        var duoPack = AddPack(duo, "Ts");
        var duoTuple = new TupleType([new SpreadType(duoPack)]);
        var item = AddField(duo, "Item", duoTuple);
        _ = AddField(duo, "Second", Optional(duoPack.ElementAt(1)));
        _ = AddConstructor(duo, [new Parameter("values", duoTuple) { IsFlattened = true }],
            Block(new ExpressionStatement(new AssignmentExpression(Node(), new FieldReferenceExpression(Node(), item),
                Reference("values", duoTuple), duoTuple))));
        _ = AddMethod(duo, "Width", integer, [],
            Returning(new MemberAccessExpression(Node(), new TypeReferenceExpression(Node(), duoPack), "Length", integer)));
        SelectForEmission(Close(duo, Pack(integer, Text)));
        _ = Close(duo, Pack(integer, Text));
        SelectForEmission(Close(duo, Pack(Text, integer)));

        var either = Declare("Either<>");
        var eitherPack = AddPack(either, "Ts");
        _ = AddField(either, "Held", Union(eitherPack.ElementAt(0), Text));
        _ = Close(either, Pack(integer, built.Type("Boolean")));

        var nest = Declare("Nest<>");
        var nestedPack = AddPack(nest, "Ts");
        _ = AddField(nest, "Held", Close(slot, nestedPack.ElementAt(1)));
        SelectForEmission(Close(nest, Pack(Text, integer)));

        var forward = Declare("Forward<>");
        var forwardedPack = AddPack(forward, "Ts");
        _ = AddField(forward, "Inner", Close(duo, Pack(new SpreadType(forwardedPack))));
        SelectForEmission(Close(forward, Pack(built.Type("Boolean"), built.Type("Char"))));

        var valueDuo = Declare("ValueDuo<>");
        var valuePack = AddPack(valueDuo, "Ts");
        valuePack.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Struct));
        _ = AddField(valueDuo, "Second", Optional(valuePack.ElementAt(1)));
        _ = Close(valueDuo, Pack(integer, new StructType("Int64", "Standard", null, null, null)));

        var spread = Declare("Spread<>");
        var spreadPack = new TypeParameter("Ts", 0, spread.Scope, spread) { PackKind = TypePackKind.Unbracketed };
        spread.TypeParametersList.Add(spreadPack);
        _ = AddField(spread, "Item", new TupleType([new SpreadType(spreadPack)]));
        _ = Close(spread, Pack(integer, integer));
    }

    private void SelectForEmission(ConstructedType instance)
    {
        emissionInputs.Add(TypeDisplay.Structural(instance), instance);
    }

    private ClassType OptionalType(string name, TypeParameterConstraintKind? bound = null)
    {
        var box = Declare(name, "K");
        var key = box.TypeParametersList[0];
        if(bound is { } kind)
        {
            key.ConstraintsList.Add(new KeywordConstraint(kind));
        }

        _ = AddField(box, "Item", Optional(key));
        return box;
    }

    private ClassType Declare(string name, params string[] parameters)
    {
        var type = Class(name);
        type.Assembly = assembly;
        type.Modifiers = Public;
        foreach(var parameter in parameters)
        {
            type.TypeParametersList.Add(new TypeParameter(parameter, type.TypeParametersList.Count, type.Scope, type));
        }

        _ = built.Model.RegisterType(type);
        definitions.Add(MistType.StripArity(name), type);
        Unit.Types.Add(type);
        return type;
    }

    private static TypeParameter AddPack(ClassType owner, string name)
    {
        var pack = new TypeParameter(name, owner.TypeParametersList.Count, owner.Scope, owner)
        {
            PackKind = TypePackKind.Bracketed,
            PackLength = 2,
        };
        owner.TypeParametersList.Add(pack);
        return pack;
    }

    private static void AddParameters(Method method, params TypeParameter[] parameters)
    {
        foreach(var parameter in parameters)
        {
            parameter.DeclaringMethod = method;
            method.TypeParametersList.Add(parameter);
        }
    }

    private static Field AddField(ClassType owner, string name, IMistType type)
    {
        var field = new Field(name, type, OwnershipKind.Unrestricted, Public) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        return field;
    }

    private static Method AddMethod(MemberType owner, string name, IMistType result, List<Parameter> parameters, Block? body = null, bool isStatic = false)
    {
        var method = new Method(name, result, parameters, Public with { IsStatic = isStatic }) { DeclaringType = owner, Body = body };
        owner.MethodsList.Add(method);
        return method;
    }

    private static Constructor AddConstructor(ClassType owner, List<Parameter> parameters, Block body)
    {
        var ctor = new Constructor(".ctor", owner, parameters, Public) { DeclaringType = owner, Body = body };
        owner.ConstructorsList.Add(ctor);
        return ctor;
    }

    private Method Take(ClassType owner, string parameter, IMistType type)
    {
        return AddMethod(owner, "Take", integer, [new Parameter(parameter, type)], Returning(Literal(integer, 1L)));
    }

    private InvocationExpression Call(
        Expression receiver, Method selected, Expression argument, IMistType? result = null, bool conditional = false)
    {
        var type = result ?? integer;
        var access = new MemberAccessExpression(Node(), receiver, "Take", type, isConditional: conditional);
        return new InvocationExpression(Node(), access, [argument], type, selected, [argument.Type]);
    }

    private LocalDeclarationStatement MethodGroup(Expression receiver, Method selected, IMistType input)
    {
        var function = new FunctionType([input], integer);
        return new LocalDeclarationStatement(new LocalVariable("take", function), new FunctionReferenceExpression(Node(), receiver, selected, function));
    }

    private static LocalReferenceExpression Reference(string name, IMistType type)
    {
        return new LocalReferenceExpression(Node(), new LocalVariable(name, type));
    }

    private ConstructedType Close(MemberType owner, params IMistType[] arguments)
    {
        return built.Interner.GetOrCreateConstructedType(owner, arguments);
    }

    private IMistType Union(params IMistType[] constituents)
    {
        return built.Interner.GetOrCreateUnionType(constituents);
    }

    private IMistType Optional(IMistType type)
    {
        return Union(type, Void);
    }

    private LiftedType Pack(params IMistType[] elements)
    {
        return built.Interner.LiftPack(built.Type("Type"), new TypePackValue(elements));
    }

    private static string Emit(MemberType type)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        TypeEmitter.EmitTypeBody(type, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}