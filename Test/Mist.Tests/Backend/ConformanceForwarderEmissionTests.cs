using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

// The forwarder implements the interface member only when it repeats the slot's signature, which Roslyn alone
// would otherwise judge.
[Trait("Tier", "1")]
public sealed class ConformanceForwarderEmissionTests
{
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);

    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData("Void", ByRefDirection.None, false, "void Probe.IContract.Act(int x) => this.Poke(x);")]
    [InlineData("Int32", ByRefDirection.Ref, false, "int Probe.IContract.Act(ref int x) => this.Poke(ref x);")]
    [InlineData("Int32", ByRefDirection.In, false, "int Probe.IContract.Act(ref readonly int x) => this.Poke(in x);")]
    [InlineData("Int32", ByRefDirection.None, true, "ref int Probe.IContract.Act(int x) => ref this.Poke(x);")]
    public void AMappingIsForwardedWithTheSlotsReturnAndPassing(string returns, ByRefDirection passing, bool refReturn, string expected)
    {
        var integer = built.Type("Int32");
        var parameter = new Parameter("x", integer, new ParameterModifier(passing == ByRefDirection.In, passing != ByRefDirection.None, OwnershipKind.Unrestricted, passing));
        var modifiers = DeclarationFragments.Public with { IsRef = refReturn };
        var contract = new AbstractType("IContract", "Probe", parentScope: null, declaringType: null, declarationNode: null) { Assembly = Source };
        var slot = new Method("Act", built.Type(returns), [parameter], modifiers) { DeclaringType = contract };
        contract.MethodsList.Add(slot);
        var conformer = new ClassType("Thing", "Probe", parentScope: null, declaringType: null, declarationNode: null) { Assembly = Source };
        var source = new Method("Poke", built.Type(returns), [parameter], modifiers) { DeclaringType = conformer };
        conformer.MethodsList.Add(source);
        conformer.ConformancesList.Add(new ConformanceDeclaration(conformer, contract, "Probe", [new MethodMapping(source, slot, contract)], [], HandBuiltModel.Node()));

        var writer = new CSharpWriter();
        var emitted = false;
        ConformanceEmitter.Emit(conformer, writer, new DiagnosticBag(), ref emitted);

        Assert.Equal(expected, writer.ToString().Trim());
    }

    [Theory]
    [InlineData(false, true, "((Probe.ISink<string>)this).Observe(p0)")]
    [InlineData(false, false, "this.Observe(p0)")]
    [InlineData(true, true, "this.Observe(p0)")]
    public void AMappedDefaultIsCalledThroughItsClosingOnlyWhereAClassHidesIt(bool structs, bool overloads, string call)
    {
        var integer = built.Type("Int32");
        var text = built.Type("String");
        var sink = new AbstractType("ISink", "Probe", new Scope(null), null, null) { Assembly = Source, Modifiers = DeclarationFragments.Public };
        var item = DeclarationFragments.Parameter(sink, sink.Scope, "E");
        var observe = new Method("Observe", integer, [new Parameter("p0", item)], DeclarationFragments.Public)
        {
            DeclaringType = sink,
            DeclarationNode = HandBuiltModel.Node(20),
            Body = DeclarationFragments.Returning(HandBuiltModel.Literal(integer, 1L)),
        };
        sink.MethodsList.Add(observe);
        var closing = built.Interner.GetOrCreateConstructedType(sink, [text]);
        var contract = new AbstractType("INamed", "Probe", new Scope(null), null, null) { Assembly = Source };
        var slot = DeclarationFragments.Method(contract, "Handle", integer, text);
        ConcreteType conformer = structs
            ? new StructType("Two", "Probe", new Scope(null), null, null) { Assembly = Source }
            : new ClassType("Two", "Probe", new Scope(null), null, null) { Assembly = Source };
        conformer.BaseAbstractTypes.Add(closing);

        if(overloads)
        {
            _ = DeclarationFragments.Method(conformer, "Observe", integer, integer);
        }

        conformer.ConformancesList.Add(new ConformanceDeclaration(
            conformer, contract, "Probe", [new MethodMapping(observe.AtDefaultClosing(closing), slot, contract)], [], HandBuiltModel.Node()));

        var writer = new CSharpWriter();
        var emitted = false;
        ConformanceEmitter.Emit(conformer, writer, new DiagnosticBag(), ref emitted);

        Assert.Equal($"int Probe.INamed.Handle(string p0) => {call};", writer.ToString().Trim());
    }
}