using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ContextAnalyzerNativeFillTests
{
    private readonly NativeSlotFragments f = new();
    private readonly ClassType contextType = HandBuiltModel.OwnedClass("Ticket");

    [Theory]
    [InlineData("interface", "owned", true)]
    [InlineData("interface", "ordinary", false)]
    [InlineData("interface", "none", false)]
    [InlineData("native", "owned", true)]
    [InlineData("native", "ordinary", false)]
    [InlineData("native", "none", false)]
    [InlineData("mist", "owned", false)]
    public void OnlyANativeMethodFillWhoseSignatureReadsAKeyIsRefused(string kind, string context, bool refused)
    {
        var native = kind == "native" ? NativeSlotFragments.Projected("Native") : null;
        var concrete = f.Source("Hook", native);

        if(native is not null)
        {
            _ = NativeSlotFragments.Slot(native, "Run", NativeSlotKind.Defaulted, f.Void);
        }
        else
        {
            var contract = new AbstractType("IHook", "Probe", new Scope(null), null, null)
            {
                Assembly = kind == "interface" ? MistAssembly.Ambient : MistAssembly.Synthetic,
            };
            concrete.BaseAbstractTypes.Add(contract);
            _ = f.Member(contract, "Run", f.Void);
        }

        var filler = f.Member(concrete, "Run", f.Void);
        var reader = f.Member(concrete, "Peek", f.Void);

        if(context != "none")
        {
            reader.ContextBindingsList.Add(new ContextBinding(context == "owned" ? contextType : f.Int, "ticket"));
        }

        var signatures = context == "owned"
            ? new Signatures(new Dictionary<object, MemberSignature> { [filler] = Reads(reader) },
                new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>())
            : Signatures.Empty;
        var findings = ContextAnalyzer.NativeFillFindings(concrete, f.Built.Interner, new Lazy<Signatures>(() => signatures), []).ToList();

        if(refused)
        {
            AssertNames(Assert.Single(findings), filler.DeclarationNode, "Run", "Run", "Peek");
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Theory]
    [InlineData("method")]
    [InlineData("property getter")]
    [InlineData("property setter")]
    [InlineData("instance indexer setter")]
    public void NativeFillReportsTheMemberNamedByTheReadingSignature(string shape)
    {
        var native = NativeSlotFragments.Projected("Native");
        var concrete = f.Source("Concrete", native);
        var reader = f.Member(concrete, "ReadTicket", f.Void);
        var block = new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(), f.Built.Type("Task"), isValueTask: false);
        var members = new Dictionary<object, MemberSignature> { [block] = Reads(reader) };
        var getter = new Dictionary<object, MemberSignature>();
        var setter = new Dictionary<object, MemberSignature>();
        SlotMember filler;

        switch(shape)
        {
            case "method":
                _ = NativeSlotFragments.Slot(native, "Run", NativeSlotKind.Defaulted, f.Void);
                var method = f.Member(concrete, "Run", f.Void);
                members[method] = Reads(block);
                filler = new SlotMember(method);
                break;

            case "property getter":
            case "property setter":
                _ = NativeSlotFragments.SlotProperty(native, "Title", NativeSlotKind.Defaulted, f.Text, settable: true);
                var property = f.MemberProperty(concrete, "Title", f.Text, settable: true);
                (shape == "property getter" ? getter : setter)[property] = Reads(block);
                filler = new SlotMember(property);
                break;

            case "instance indexer setter":
                var contract = new AbstractType("IIndexed", "Probe", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
                concrete.BaseAbstractTypes.Add(contract);
                contract.IndexersList.Add(Indexer(contract));
                var indexer = Indexer(concrete);
                concrete.IndexersList.Add(indexer);
                setter[indexer] = Reads(block);
                filler = new SlotMember(indexer);
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(shape));
        }

        var signatures = new Lazy<Signatures>(() => new Signatures(members, getter, setter));
        var judged = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var finding = Assert.Single(ContextAnalyzer.NativeFillFindings(concrete, f.Built.Interner, signatures, judged));

        AssertNames(finding, filler.DeclarationNode, filler.Name, filler.Name, reader.Name);
        Assert.Empty(ContextAnalyzer.NativeFillFindings(concrete, f.Built.Interner, signatures, judged));
    }

    [Theory]
    [InlineData("Dispose", false)]
    [InlineData("Dispose", true)]
    [InlineData("Reset", false)]
    [InlineData("Reset", true)]
    public void OnlyTheMappedMemberFillsAnExplicitDotNetInterface(string name, bool unmappedReads)
    {
        var concrete = f.Source("Hook", null);
        var contract = new AbstractType(
            name == "Dispose" ? "IDisposable" : "IEnumerator", name == "Dispose" ? "System" : "System.Collections", new Scope(null), null, null)
        {
            Assembly = MistAssembly.Ambient,
        };
        var slot = f.Member(contract, name, f.Void);
        var mapped = f.Member(concrete, "Finish", f.Void);
        var unmapped = f.Member(concrete, name, f.Void);
        var reader = f.Member(concrete, "ReadTicket", f.Void);
        concrete.ConformancesList.Add(new ConformanceDeclaration(
            concrete, contract, "Probe", [new MethodMapping(mapped, slot, contract)], [], HandBuiltModel.Node()));
        var signatures = new Lazy<Signatures>(() => new Signatures(
            new Dictionary<object, MemberSignature> { [unmappedReads ? unmapped : mapped] = Reads(reader) },
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>()));
        var findings = ContextAnalyzer.NativeFillFindings(concrete, f.Built.Interner, signatures, []).ToList();

        if(unmappedReads)
        {
            Assert.Empty(findings);
        }
        else
        {
            AssertNames(Assert.Single(findings), mapped.DeclarationNode, mapped.Name, name, reader.Name);
        }
    }

    [Theory]
    [InlineData("MoveNext", true)]
    [InlineData("Current getter", true)]
    [InlineData("Current setter", false)]
    [InlineData("GetEnumerator", true)]
    public void AFillOfAStandardEnumerationSlotIsJudgedAsANativeFill(string shape, bool refused)
    {
        var contract = new AbstractType(shape == "GetEnumerator" ? "IEnumerable<>" : "IEnumerator<>", "Standard", new Scope(null), null, null);
        var concrete = f.Source("Sequence", null);
        concrete.BaseAbstractTypes.Add(contract);
        var reader = f.Member(concrete, "ReadTicket", f.Void);
        var members = new Dictionary<object, MemberSignature>();
        var getter = new Dictionary<object, MemberSignature>();
        var setter = new Dictionary<object, MemberSignature>();
        SlotMember filler;

        if(shape is "MoveNext" or "GetEnumerator")
        {
            _ = f.Member(contract, shape, f.Void);
            var method = f.Member(concrete, shape, f.Void);
            members[method] = Reads(reader);
            filler = new SlotMember(method);
        }
        else
        {
            _ = f.MemberProperty(contract, "Current", f.Int, settable: false);
            var property = f.MemberProperty(concrete, "Current", f.Int, settable: true);
            (shape == "Current getter" ? getter : setter)[property] = Reads(reader);
            filler = new SlotMember(property);
        }

        var signatures = new Lazy<Signatures>(() => new Signatures(members, getter, setter));
        var findings = ContextAnalyzer.NativeFillFindings(concrete, f.Built.Interner, signatures, []).ToList();

        if(refused)
        {
            AssertNames(Assert.Single(findings), filler.DeclarationNode, filler.Name, filler.Name, reader.Name);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void GetterOnlyInterfaceUsesOnlyTheFillersGetterSignature(bool indexer, bool getterReads)
    {
        var contract = new AbstractType("IReadable", "Probe", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        var concrete = f.Source("Readable", null);
        concrete.BaseAbstractTypes.Add(contract);
        var reader = f.Member(concrete, "ReadTicket", f.Void);
        SlotMember filler;

        if(indexer)
        {
            contract.IndexersList.Add(Indexer(contract, settable: false));
            var implemented = Indexer(concrete);
            concrete.IndexersList.Add(implemented);
            filler = new SlotMember(implemented);
        }
        else
        {
            _ = f.MemberProperty(contract, "Count", f.Int, settable: false);
            filler = new SlotMember(f.MemberProperty(concrete, "Count", f.Int, settable: true));
        }

        var getter = new Dictionary<object, MemberSignature>();
        var setter = new Dictionary<object, MemberSignature>();
        (getterReads ? getter : setter).Add(filler.Member, Reads(reader));
        var signatures = new Lazy<Signatures>(() => new Signatures(new Dictionary<object, MemberSignature>(), getter, setter));
        var findings = ContextAnalyzer.NativeFillFindings(concrete, f.Built.Interner, signatures, []).ToList();

        if(getterReads)
        {
            AssertNames(Assert.Single(findings), filler.DeclarationNode, filler.Name, filler.Name, reader.Name);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    private Indexer Indexer(MemberType owner, bool settable = true)
    {
        return new Indexer(f.Text, [new Parameter("i", f.Int)], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            DeclarationNode = HandBuiltModel.Node(30),
            Getter = new PropertyAccessor(),
            Setter = settable ? new PropertyAccessor() : null,
        };
    }

    private MemberSignature Reads(object through)
    {
        return MemberSignature.Nothing with { Reads = [new ContextRead(contextType, Holder.Frozen, through)] };
    }

    private void AssertNames(Finding finding, Storm.Runtime.SyntaxNode? at, string member, string slot, string through)
    {
        Assert.Same(ProgramAnalysisDiagnostics.OwnedContextReadBySlotFill, finding.Descriptor);
        Assert.Same(at, finding.At);
        Assert.Equal([new NameValue(member), new NameValue(slot), DiagnosticSnapshot.Type(contextType), new NameValue(through)], finding.Args);
    }
}