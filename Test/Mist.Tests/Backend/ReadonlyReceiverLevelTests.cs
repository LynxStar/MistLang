using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A struct member whose level on <c>this</c> is borrowed lends its own storage to what it calls (ownership-v3
/// Requirement 21.6), which C# allows only from a member that is not <c>readonly</c>.
/// </summary>
[Trait("Tier", "2")]
public sealed class ReadonlyReceiverLevelTests
{
    private readonly StructType meter = HandBuiltModel.OwnedStruct("Meter");
    private readonly ClassType integer = new HandBuiltModel().Type("Int32");
    private readonly Method bump;

    public ReadonlyReceiverLevelTests()
    {
        var block = new ExtensionBlock("self", "", new Scope(null), new ExtensionBlockDeclarationNode())
        {
            CarrierName = "MeterExtensions",
            ResolvedReceiverType = meter,
            Receiver = new LocalVariable("self", meter) { IsReceiver = true },
        };
        bump = new Method("BumpNow", integer, [], new MemberModifiers { IsReadonly = true }) { DeclaringBlock = block };
    }

    [Theory]
    [InlineData(ThisTier.Borrowed, "public int ByMethod()", "BumpNow(ref this)")]
    [InlineData(ThisTier.ReadonlyRef, "public readonly int ByMethod()", "BumpNow(this)")]
    public void AMethodLendsItsOwnReceiverToAWritingExtension(ThisTier level, string header, string call)
    {
        var method = new Method("ByMethod", integer, [], CloneFragments.Public) { DeclaringType = meter, Body = ExtensionContractFragments.Returning(OnThis()) };
        using var signatures = StructReceivers.Enter(new Signatures(Levels(level, method, bump), Levels(level), Levels(level)));
        var writer = new CSharpWriter();

        MethodEmitter.Emit(method, ReadonlyEmission.For(meter).OnMethod(method), writer, new DiagnosticBag());

        Assert.Contains(header, writer.ToString(), StringComparison.Ordinal);
        Assert.Contains($"MeterExtensions.{call}", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ThisTier.Borrowed, false, false)]
    [InlineData(ThisTier.Borrowed, true, false)]
    [InlineData(ThisTier.ReadonlyRef, false, true)]
    [InlineData(ThisTier.ReadonlyRef, true, true)]
    public void AGetterIsReadonlyOnlyBelowTheBorrowedLevel(ThisTier level, bool settable, bool isReadonly)
    {
        var setter = settable ? new PropertyAccessor { IsAuto = true } : null;
        var next = new Property("Next", integer, CloneFragments.Public) { DeclaringType = meter, Getter = new PropertyAccessor { ExpressionBody = OnThis() }, Setter = setter };
        var at = new Indexer(integer, [], CloneFragments.Public) { DeclaringType = meter, Getter = new PropertyAccessor { ExpressionBody = OnThis() }, Setter = setter };
        meter.PropertiesList.Add(next);
        using var signatures = StructReceivers.Enter(new Signatures(Levels(level), Levels(level, next, at), Levels(level)));
        var emission = ReadonlyEmission.For(meter);

        Assert.Equal(isReadonly, settable ? emission.OnGetterOf(next) : emission.OnProperty(next));
        Assert.Equal(isReadonly, settable ? emission.OnGetterOf(at) : emission.OnIndexer(at));
    }

    private InvocationExpression OnThis()
    {
        return CloneFragments.Call(bump, new ThisExpression(HandBuiltModel.Node(), meter), 0);
    }

    private static Dictionary<object, MemberSignature> Levels(ThisTier level, params object[] members)
    {
        return members.ToDictionary(member => member, _ => MemberSignature.Nothing with { Level = level });
    }
}