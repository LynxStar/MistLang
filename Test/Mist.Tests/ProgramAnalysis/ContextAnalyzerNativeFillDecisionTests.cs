using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Storm.Runtime;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ContextAnalyzerNativeFillDecisionTests
{
    private readonly ClassType contextType = HandBuiltModel.OwnedClass("Ticket");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MethodFillReportsOnlyAPublishedRead(bool reads)
    {
        var node = HandBuiltModel.Node();
        var method = new Method("Run", contextType, [], default) { DeclarationNode = node };
        var members = new Dictionary<object, MemberSignature>();

        if(reads)
        {
            members.Add(method, ReadingSignature());
        }

        var signatures = new Lazy<Signatures>(() => new Signatures(
            members, new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>()));
        var finding = ContextAnalyzer.NativeFillFinding(new ContextAnalyzer.NativeFill(new SlotMember(method), "Invoke"), signatures);

        if(reads)
        {
            AssertRead(finding, node, "Run", "Invoke");
        }
        else
        {
            Assert.Null(finding);
        }
    }

    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(false, false, true, false)]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, false, true)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, true, true)]
    public void AccessorFillReportsOnlyAReadExposedByTheSlot(bool indexer, bool slotHasSetter, bool setterReads, bool refused)
    {
        var node = HandBuiltModel.Node();
        var slot = AccessorMember(indexer, "Count", slotHasSetter, null);
        var filler = AccessorMember(indexer, "Size", settable: true, node);
        var getter = new Dictionary<object, MemberSignature>();
        var setter = new Dictionary<object, MemberSignature>();
        (setterReads ? setter : getter).Add(filler.Member, ReadingSignature());

        var signatures = new Lazy<Signatures>(() => new Signatures(new Dictionary<object, MemberSignature>(), getter, setter));
        var finding = ContextAnalyzer.NativeFillFinding(new ContextAnalyzer.NativeFill(filler, slot.Name, slot), signatures);

        if(refused)
        {
            AssertRead(finding, node, filler.Name, slot.Name);
        }
        else
        {
            Assert.Null(finding);
        }
    }

    [Theory]
    [InlineData("constructor", "the constructor of Holder")]
    [InlineData("type", "Holder")]
    public void MethodFillNamesTheConstructionTheReadIsReachedThrough(string shape, string through)
    {
        var node = HandBuiltModel.Node();
        var method = new Method("Run", contextType, [], default) { DeclarationNode = node };
        var holder = HandBuiltModel.Class("Holder");
        object reached = shape == "constructor" ? new Constructor("Holder", holder, [], default) { DeclaringType = holder } : holder;
        var signatures = new Lazy<Signatures>(() => new Signatures(
            new Dictionary<object, MemberSignature> { [method] = ReadingSignature(reached) },
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>()));
        var finding = ContextAnalyzer.NativeFillFinding(new ContextAnalyzer.NativeFill(new SlotMember(method), "Invoke"), signatures);

        AssertRead(finding, node, "Run", "Invoke", through);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReadingGetterIsNotReportedForASetOnlySlot(bool indexer)
    {
        var slot = AccessorMember(indexer, "Count", settable: true, null, gettable: false);
        var filler = AccessorMember(indexer, "Size", settable: true, HandBuiltModel.Node());
        var getter = new Dictionary<object, MemberSignature> { [filler.Member] = ReadingSignature() };
        var signatures = new Lazy<Signatures>(() => new Signatures(
            new Dictionary<object, MemberSignature>(), getter, new Dictionary<object, MemberSignature>()));

        Assert.Null(ContextAnalyzer.NativeFillFinding(new ContextAnalyzer.NativeFill(filler, slot.Name, slot), signatures));
    }

    private SlotMember AccessorMember(bool indexer, string name, bool settable, SyntaxNode? node, bool gettable = true)
    {
        var getter = gettable ? new PropertyAccessor() : null;
        var setter = settable ? new PropertyAccessor() : null;
        return indexer
            ? new SlotMember(new Indexer(contextType, [], default) { Getter = getter, Setter = setter, DeclarationNode = node })
            : new SlotMember(new Property(name, contextType, default) { Getter = getter, Setter = setter, DeclarationNode = node });
    }

    private MemberSignature ReadingSignature(object? through = null)
    {
        var reader = through ?? new Method("ReadTicket", contextType, [], default);
        return MemberSignature.Nothing with { Reads = [new ContextRead(contextType, Holder.Frozen, reader)] };
    }

    private void AssertRead(Finding? finding, SyntaxNode node, string member, string slot, string through = "ReadTicket")
    {
        var report = Assert.IsType<Finding>(finding);
        Assert.Same(ProgramAnalysisDiagnostics.OwnedContextReadBySlotFill, report.Descriptor);
        Assert.Same(node, report.At);
        Assert.Equal([new NameValue(member), new NameValue(slot), DiagnosticSnapshot.Type(contextType), new NameValue(through)], report.Args);
    }
}