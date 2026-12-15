using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class BorrowedCarrierForwardingTests
{
    private readonly LifetimeFragments f = new();
    private readonly StructType gauge = HandBuiltModel.OwnedStruct("Gauge");
    private readonly StructType meter = HandBuiltModel.OwnedStruct("Meter");

    [Theory]
    [InlineData("plain", "in view.ReadonlyNative")]
    [InlineData("optional", "MistOptionalReadOnlyLoan<Gauge>.FromGenericLoan(view)")]
    [InlineData("union", "Union_Gauge_Meter.ReadOnlyBorrow.FromGenericLoan(view)")]
    public void AClosedReadonlySlotForwardsTheGenericLoanToItsAnswer(string shape, string expected)
    {
        var closed = shape == "plain" ? (IMistType)f.Int32 : Carrier(shape == "optional");
        var generic = new TypeParameter("T", 0, f.Sink.Scope, f.Sink);
        var slot = f.Function("Read", HandBuiltModel.Block(), Readonly("view", generic));
        var answer = f.Function("Read", HandBuiltModel.Block(), Readonly("view", closed));
        var closing = TypeSubstitution.ForParameters([generic], [closed]);
        var diagnostics = new DiagnosticBag();

        var (_, arguments) = MethodEmitter.Forwarder(slot, answer, "Read", diagnostics, closing);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal(expected, arguments);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AGenericReadonlyReborrowReceivesTheLendersLocation(bool optional)
    {
        var carrier = Carrier(optional);
        var input = Borrowed(carrier);
        var generic = new TypeParameter("T", 0, f.Sink.Scope, f.Sink);
        var read = Readonly("view", generic);
        var copy = f.Local("observed", generic);
        var observe = f.Function("Observe", HandBuiltModel.Block(Declare(copy, Ref(read))), read);
        observe.TypeParametersList.Add(generic);
        generic.DeclaringMethod = observe;
        var node = HandBuiltModel.Node();
        var reference = new MethodReferenceExpression(node, observe, [carrier]);
        var call = new InvocationExpression(node, reference, [Ref(input)], f.Void, observe, [carrier]);
        var forward = f.Function("Forward", HandBuiltModel.Block(Run(call)), input);

        Assert.Equal("scoped MistGenericReadonlyLoan<T> view", ParameterEmitter.Emit([read], new DiagnosticBag(), method: observe));
        Assert.Contains("(input.AsGenericLoan());", EmittedMethod(forward));
        Assert.Contains("observed = view.Value;", EmittedMethod(observe));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void ARefReturningMethodCanReadALiveGenericLoanAndReturnAnIndependentLocation(bool optional, bool readOnlyResult)
    {
        var carrier = Carrier(optional);
        var input = Borrowed(carrier);
        var generic = new TypeParameter("T", 0, f.Sink.Scope, f.Sink);
        var source = Readonly("view", generic);
        var observed = f.Local("observed", generic);
        var field = new Field("Sentinel", f.Int32, default, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var node = HandBuiltModel.Node();
        var read = new Method("Read", f.Int32, [source],
            new MemberModifiers { IsStatic = true, IsRef = true, ReturnsReadonlyRef = readOnlyResult })
        {
            DeclaringType = f.Sink,
            Body = HandBuiltModel.Block(Declare(observed, Ref(source)),
                new ReturnStatement(new FieldReferenceExpression(node, field), f.Int32, isRef: true)),
        };
        read.TypeParametersList.Add(generic);
        generic.DeclaringMethod = read;
        var reference = new MethodReferenceExpression(node, read, [carrier]);
        var call = new InvocationExpression(node, reference, [Ref(input)], f.Int32, read, [carrier]);
        var result = new LocalVariable("result", f.Int32) { IsRef = true, IsReadonly = readOnlyResult };
        var forward = f.Function("Forward", HandBuiltModel.Block(Declare(result, call)), input);

        Assert.Equal("scoped MistGenericReadonlyLoan<T> view", ParameterEmitter.Emit([source], new DiagnosticBag(), method: read));
        var resultSpecifier = readOnlyResult ? "ref readonly int" : "ref int";
        Assert.Equal(resultSpecifier, MethodEmitter.EmitReturnType(read));
        var emittedBody = EmittedMethod(read);
        Assert.Contains("observed = view.Value;", emittedBody);
        Assert.Contains("return ref Sink.Sentinel;", emittedBody);
        var emittedCall = EmittedMethod(forward);
        Assert.Contains($"{resultSpecifier} result = ref ", emittedCall);
        Assert.Contains("(input.AsGenericLoan());", emittedCall);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AGenericReadonlyRefResultCarriesTheLoanIntoAnAlias(bool optional)
    {
        var carrier = Carrier(optional);
        var input = Borrowed(carrier);
        var generic = new TypeParameter("T", 0, f.Sink.Scope, f.Sink);
        var source = Readonly("source", generic);
        var identity = new Method("Identity", generic, [source],
            new MemberModifiers { IsStatic = true, IsRef = true, ReturnsReadonlyRef = true })
        {
            DeclaringType = f.Sink,
            Body = HandBuiltModel.Block(new ReturnStatement(Ref(source), generic, isRef: true)),
        };
        identity.TypeParametersList.Add(generic);
        generic.DeclaringMethod = identity;
        var node = HandBuiltModel.Node();
        var reference = new MethodReferenceExpression(node, identity, [carrier]);
        var call = new InvocationExpression(node, reference, [Ref(input)], carrier, identity, [carrier]);
        var alias = new LocalVariable("alias", carrier) { IsRef = true, IsReadonly = true };
        var copy = f.Local("observed", carrier);
        var read = f.Function("Read", HandBuiltModel.Block(Declare(alias, call), Declare(copy, Ref(alias))), input);

        Assert.Equal("MistGenericReadonlyLoan<T> source", ParameterEmitter.Emit([source], new DiagnosticBag(), method: identity));
        Assert.Equal("MistGenericReadonlyLoan<T>", MethodEmitter.EmitReturnType(identity));
        Assert.Equal("return source;", EmittedMethod(identity));

        var emitted = EmittedMethod(read);
        Assert.Contains("var alias = ", emitted);
        Assert.Contains(".FromGenericLoan(Identity", emitted);
        Assert.Contains("(input.AsGenericLoan()));", emitted);
        Assert.Contains("observed = alias.Value;", emitted);
        Assert.DoesNotContain(".ReadonlyNative", emitted);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void AReadonlyLocalAliasesTheIncomingLoan(bool optional, bool readonlyParameter)
    {
        var carrier = Carrier(optional);
        var input = readonlyParameter ? Readonly("input", carrier) : Borrowed(carrier);
        var alias = new LocalVariable("alias", carrier) { IsRef = true, IsReadonly = true };
        var copy = f.Local("observed", carrier);
        var method = f.Function("Read", HandBuiltModel.Block(Declare(alias, Ref(input)), Declare(copy, Ref(alias))), input);

        var emitted = EmittedMethod(method);

        Assert.DoesNotContain("ref readonly", emitted);
        Assert.Contains("observed = input.Value;", emitted);
    }

    [Theory]
    [InlineData(true, "MistOptionalReadOnlyLoan<Gauge>")]
    [InlineData(false, "Union_Gauge_Meter.ReadOnlyBorrow")]
    public void AReadonlyReborrowReceivesTheLoanAndReadsItsCurrentValue(bool optional, string view)
    {
        var carrier = Carrier(optional);
        var input = Borrowed(carrier);
        var read = Readonly("view", carrier);
        var copy = f.Local("observed", carrier);
        var observer = f.Function("Observe", HandBuiltModel.Block(Declare(copy, Ref(read))), read);
        var forward = f.Function("Forward", HandBuiltModel.Block(Run(f.Call(observer, Ref(input)))), input);
        var runtime = new CSharpWriter();
        if(optional)
        {
            BorrowedCarrier.EmitOptional(runtime);
        }
        else
        {
            UnionCarrierEmitter.Emit("Union_Gauge_Meter", carrier, new Dictionary<string, UnionType>(), runtime);
        }

        Assert.Equal($"scoped {view} view", ParameterEmitter.Emit([read], new DiagnosticBag(), method: observer));
        Assert.Contains("Sink.Observe(input);", EmittedMethod(forward));
        Assert.Contains("observed = view.Value;", EmittedMethod(observer));
        Assert.Contains(optional ? "new MistOptionalReadOnlyLoan<T>(in loan.member)" : "new ReadOnlyBorrow(in loan.member1)", runtime.ToString());
    }

    [Theory]
    [InlineData(true, "MistOptionalLoan<Gauge>")]
    [InlineData(false, "Union_Gauge_Meter.Borrow")]
    public void AHostedChainArgumentUsesTheConstructorsLoanParameter(bool optional, string loan)
    {
        var carrier = Carrier(optional);
        var input = Borrowed(carrier);
        var change = f.Function("Change", HandBuiltModel.Block(), Borrowed(carrier));
        var result = new Method("Result", f.Int32, [new Parameter("unit", f.Void)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var parent = HandBuiltModel.Class("Parent");
        var derived = HandBuiltModel.Class("Derived");
        derived.BaseType = parent;
        var target = new Constructor(parent.Name, parent, [new Parameter("result", f.Int32)], default);
        var constructor = new Constructor(derived.Name, derived, [input], default)
        {
            ChainKind = ConstructorChainKind.Base,
            ChainedConstructor = target,
            ChainParameterTypes = [f.Int32],
            ChainArgumentsList = { f.Call(result, f.Call(change, Ref(input))) },
        };

        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        ConstructorEmitter.Emit(constructor, derived, writer, diagnostics);
        var emitted = writer.ToString();

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Matches($@"\(scoped {Regex.Escape(loan)} input\) : base\(__ChainArgument\d+\(input\)\)", emitted);
        Assert.Matches($@"private static int __ChainArgument\d+\(scoped {Regex.Escape(loan)} input\)", emitted);
        Assert.Contains("Sink.Change(input);", emitted);
    }

    [Theory]
    [InlineData(true, "MistOptionalLoan<Gauge>")]
    [InlineData(false, "Union_Gauge_Meter.Borrow")]
    public void AnAbsorbedInitializerKeepsTheLoanInItsChainAndBody(bool optional, string loan)
    {
        var carrier = Carrier(optional);
        var input = Borrowed(carrier);
        var change = f.Function("Change", HandBuiltModel.Block(), Borrowed(carrier));
        var parent = HandBuiltModel.Struct("Parent");
        var middle = HandBuiltModel.Struct("Middle");
        middle.BaseType = parent;
        var target = new Constructor(parent.Name, parent, [Borrowed(carrier)], default);
        var constructor = new Constructor(middle.Name, middle, [input], default)
        {
            ChainKind = ConstructorChainKind.Base,
            ChainedConstructor = target,
            ChainParameterTypes = [carrier],
            ChainArgumentsList = { Ref(input) },
            Body = HandBuiltModel.Block(Run(f.Call(change, Ref(input)))),
        };
        middle.ConstructorsList.Add(constructor);
        var names = new Dictionary<StructType, string> { [parent] = "__Parent_ctor", [middle] = "__Middle_ctor" };

        var emitted = false;
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        StructInitEmitter.EmitFor(new AbsorbedAncestor(middle, middle), names, writer, diagnostics, ref emitted);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains($"void __Middle_ctor(scoped {loan} input)", writer.ToString());
        Assert.Contains("__Parent_ctor(input);", writer.ToString());
        Assert.Contains("Sink.Change(input);", writer.ToString());
    }

    private UnionType Carrier(bool optional)
    {
        return new UnionType([gauge, optional ? f.Void : meter]);
    }

    private static Parameter Borrowed(UnionType type)
    {
        return new Parameter("input", type, new ParameterModifier(false, false, OwnershipKind.Borrowed));
    }

    private static Parameter Readonly(string name, IMistType type)
    {
        return new Parameter(name, type, new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In));
    }
}