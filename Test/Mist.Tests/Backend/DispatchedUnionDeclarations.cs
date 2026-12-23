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
using static Mist.Tests.Helpers.DeclarationFragments;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend;

internal sealed class DispatchedUnionDeclarations
{
    private readonly HandBuiltModel built = new();
    private readonly CompilationUnit unit = new() { SourcePath = "dispatch.mist" };
    private readonly MistAssembly assembly;
    private readonly StructType integer = new("Int32", "Standard", null, null, null) { Modifiers = Public };

    public DispatchedUnionDeclarations(bool defaulted, Accessibility access = Accessibility.Public)
    {
        assembly = built.Model.AddSelfAssembly("Probe");
        assembly.CompilationUnits.Add(unit);
        built.Type("String").Modifiers = Public;
        Hidden = Declare("Hidden", Accessibility.Internal);
        Compiled = Class("Compiled");
        Compiled.Assembly = new MistAssembly("Framework", MistAssemblyKind.Ambient);
        Compiled.Modifiers = Hidden.Modifiers;
        Contract = new AbstractType("IRun", "Probe", null, null, null) { Assembly = assembly, Modifiers = Public with { Accessibility = access } };
        Register(Contract);
        Slot = Run(Contract, writesUnion: !defaulted, defaulted ? Returning(Literal(integer, 0L)) : null);
        Splitting = Run(Implementing("Splitting", Accessibility.Internal), writesUnion: true, Returning(Literal(integer, 1L)), inBody: defaulted);
        Sibling = Run(Implementing("Sibling", access), writesUnion: !defaulted, Returning(Literal(integer, 2L)));
    }

    public IMistType Integer => integer;

    public ClassType Hidden { get; }

    public ClassType Compiled { get; }

    public AbstractType Contract { get; }

    public Method Slot { get; }

    public Method Splitting { get; }

    public Method Sibling { get; }

    public void Call(Method method, IMistType argument)
    {
        built.Model.GenericCalls.Record(method, [argument]);
    }

    public void CallGrowing(Method caller)
    {
        var wrapper = Declare("Wrap<>", Accessibility.Public);
        wrapper.TypeParametersList.Add(new TypeParameter("V", 0, wrapper.Scope, wrapper));
        Call(caller, built.Interner.GetOrCreateConstructedType(wrapper, [caller.TypeParametersList[0]]));
    }

    public Method Helper()
    {
        return Run(Declare("Helper", Accessibility.Public), writesUnion: false, Returning(Literal(integer, 3L)));
    }

    public Method DefaultTakenBy(string name, Accessibility access)
    {
        var contract = new AbstractType("IOther", "Probe", null, null, null) { Assembly = assembly, Modifiers = Contract.Modifiers };
        Register(contract);
        Declare(name, access).BaseAbstractTypes.Add(contract);
        return Run(contract, writesUnion: false, Returning(Literal(integer, 4L)));
    }

    public Method Qualified(MemberType owner)
    {
        owner.BaseAbstractTypes.Add(Contract);
        return Run(owner, writesUnion: true, Returning(Literal(integer, 6L)), closing: Contract);
    }

    public void DropTaskIn(Method method)
    {
        _ = built.Model.RegisterType(new ClassType("Task<>", "Standard", new Scope(null), null, null));
        built.Model.TaskDrops.RecordDrop(method);
    }

    public StructType DeclareStruct(string name)
    {
        var type = new StructType(name, "Probe", new Scope(null), null, null) { Assembly = assembly, Modifiers = Public };
        Register(type);
        return type;
    }

    public Method SecondSlotOfSibling(bool defaulted, bool framework = false)
    {
        var contract = new AbstractType("IOther", "Probe", null, null, null)
        {
            Assembly = framework ? new MistAssembly("Framework", MistAssemblyKind.Ambient) : assembly,
            Modifiers = Contract.Modifiers,
        };
        _ = built.Model.RegisterType(contract);
        ((ClassType)Sibling.DeclaringType!).BaseAbstractTypes.Add(contract);
        return Run(contract, writesUnion: false, defaulted ? Returning(Literal(integer, 4L)) : null);
    }

    public Method AnotherAnswering(Method slot)
    {
        var type = Declare("Another", Accessibility.Public);
        type.BaseAbstractTypes.Add((AbstractType)slot.DeclaringType!);
        return Run(type, writesUnion: false, Returning(Literal(integer, 5L)));
    }

    public IDisposable Enter()
    {
        var diagnostics = new DiagnosticBag();
        var scope = UnionSpecialization.Enter(built.Model, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return scope;
    }

    public string Emit(MemberType type)
    {
        using var promotion = AsyncPromotion.Enter(built.Model);
        using var specialization = Enter();
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        TypeEmitter.EmitTypeBody(type, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    public ClassType Implementing(string name, Accessibility access)
    {
        var type = Declare(name, access);
        type.BaseAbstractTypes.Add(Contract);
        return type;
    }

    public StructType ImplementingStruct(string name)
    {
        var type = Struct(name);
        type.Assembly = assembly;
        type.Modifiers = Public;
        type.BaseAbstractTypes.Add(Contract);
        Register(type);
        return type;
    }

    public StructType StructDerivingFrom(StructType? parent, string name)
    {
        var type = Struct(name);
        type.Assembly = assembly;
        type.Modifiers = Public;
        type.BaseType = parent;
        Register(type);
        return type;
    }

    public void DefaultCallingSlot(string name)
    {
        var callee = new MethodReferenceExpression(Node(), Slot, [integer]);
        Contract.MethodsList.Add(new Method(name, integer, [], Public)
        {
            DeclaringType = Contract,
            Body = Returning(new InvocationExpression(Node(), callee, [Literal(integer, 5L)], integer, Slot, [integer])),
        });
    }

    public ClassType Qualifying(string name)
    {
        var type = Implementing(name, Accessibility.Public);
        _ = Run(type, writesUnion: false, Returning(Literal(integer, 6L)), closing: Contract);
        return type;
    }

    public ClassType Mapping(string name)
    {
        var type = Declare(name, Accessibility.Public);
        var own = Run(type, writesUnion: false, Returning(Literal(integer, 7L)));
        type.ConformancesList.Add(new ConformanceDeclaration(type, Contract, "Probe", [new MethodMapping(own, Slot, Contract)], [], Node()));
        return type;
    }

    public void Fill(StructType type)
    {
        _ = Run(type, writesUnion: false, Returning(Literal(integer, 7L)));
    }

    public StructType MappingStruct(string name, bool fills)
    {
        var type = StructDerivingFrom(null, name);
        if(fills)
        {
            Fill(type);
        }

        var other = Run(type, writesUnion: false, Returning(Literal(integer, 8L)), name: "Go");
        type.ConformancesList.Add(new ConformanceDeclaration(type, Contract, "Probe", [new MethodMapping(other, Slot, Contract)], [], Node()));
        return type;
    }

    public ClassType MappingOntoClosed(string name, IMistType called, bool lent)
    {
        var contract = new AbstractType("IKeyed<>", "Probe", null, null, null) { Assembly = assembly, Modifiers = Public };
        Register(contract);
        var key = new TypeParameter("K", 0, contract.Scope, contract);
        contract.TypeParametersList.Add(key);
        var modifier = new ParameterModifier(lent, lent, OwnershipKind.Unrestricted, lent ? ByRefDirection.In : ByRefDirection.None);
        var slot = Run(contract, writesUnion: false, Returning(Literal(integer, 8L)));
        slot.ParametersList.Insert(0, new Parameter("key", key, modifier));
        var closing = built.Interner.GetOrCreateConstructedType(contract, [integer]);
        var splitting = Declare("Keyed", Accessibility.Public);
        splitting.BaseAbstractTypes.Add(closing);
        Run(splitting, writesUnion: true, Returning(Literal(integer, 9L)), inBody: true).ParametersList.Insert(0, new Parameter("key", integer, modifier));

        var type = Declare(name, Accessibility.Public);
        var own = Run(type, writesUnion: false, Returning(Literal(integer, 7L)));
        own.ParametersList.Insert(0, new Parameter("key", integer, modifier));
        var closed = new Method(slot.Name, integer, [new Parameter("key", integer, modifier), slot.ParametersList[1]], slot.Modifiers) { DeclaringType = contract };
        closed.TypeParametersList.AddRange(slot.TypeParametersList);
        type.ConformancesList.Add(new ConformanceDeclaration(type, closing, "Probe", [new MethodMapping(own, closed, closing) { DeclaredSlot = slot }], [], Node()));
        Call(slot, called);
        return type;
    }

    private Method Run(MemberType owner, bool writesUnion, Block? body, bool inBody = false, IMistType? closing = null, string name = "Run")
    {
        var parameter = new TypeParameter("T", 0, owner.Scope, null);
        var union = writesUnion ? built.Interner.GetOrCreateUnionType([parameter, built.Type("String")]) : null;
        var method = new Method(name, integer, [new Parameter("value", inBody || union is null ? parameter : union)], Public)
        {
            DeclaringType = owner,
            Body = body,
            ImplementedClosing = closing,
        };
        parameter.DeclaringMethod = method;
        method.TypeParametersList.Add(parameter);
        owner.MethodsList.Add(method);
        return method;
    }

    public ClassType Declare(string name, Accessibility access)
    {
        var type = Class(name);
        type.Assembly = assembly;
        type.Modifiers = Public with { Accessibility = access };
        Register(type);
        return type;
    }

    private void Register(MemberType type)
    {
        _ = built.Model.RegisterType(type);
        unit.Types.Add(type);
    }
}