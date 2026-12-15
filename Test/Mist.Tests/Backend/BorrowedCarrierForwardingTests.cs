using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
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
    [InlineData(true, "MistOptionalReadOnlyLoan<Gauge>")]
    [InlineData(false, "Union_Gauge_Meter.ReadOnlyBorrow")]
    public void AReadonlyReborrowReceivesTheLoanAndReadsItsCurrentValue(bool optional, string view)
    {
        var carrier = Carrier(optional);
        var input = Borrowed(carrier);
        var read = new Parameter("view", carrier, new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In));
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
}