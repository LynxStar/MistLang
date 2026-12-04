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

    private SlotMember AccessorMember(bool indexer, string name, bool settable, SyntaxNode? node)
    {
        var getter = new PropertyAccessor();
        var setter = settable ? new PropertyAccessor() : null;
        return indexer
            ? new SlotMember(new Indexer(contextType, [], default) { Getter = getter, Setter = setter, DeclarationNode = node })
            : new SlotMember(new Property(name, contextType, default) { Getter = getter, Setter = setter, DeclarationNode = node });
    }

    private MemberSignature ReadingSignature()
    {
        var reader = new Method("ReadTicket", contextType, [], default);
        return MemberSignature.Nothing with { Reads = [new ContextRead(contextType, Holder.Frozen, reader)] };
    }

    private void AssertRead(Finding? finding, SyntaxNode node, string member, string slot)
    {
        var report = Assert.IsType<Finding>(finding);
        Assert.Same(ProgramAnalysisDiagnostics.OwnedContextReadBySlotFill, report.Descriptor);
        Assert.Same(node, report.At);
        Assert.Equal([new NameValue(member), new NameValue(slot), DiagnosticSnapshot.Type(contextType), new NameValue("ReadTicket")], report.Args);
    }
}