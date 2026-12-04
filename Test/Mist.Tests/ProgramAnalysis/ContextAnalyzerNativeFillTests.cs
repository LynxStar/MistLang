using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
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
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void OnlyANativeMethodFillWhoseSignatureReadsAKeyIsRefused(bool ambient, bool reads, bool refused)
    {
        var contract = new AbstractType("IHook", "Probe", new Scope(null), null, null)
        {
            Assembly = ambient ? MistAssembly.Ambient : MistAssembly.Synthetic,
        };
        var concrete = f.Source("Hook", null);
        concrete.BaseAbstractTypes.Add(contract);
        _ = f.Member(contract, "Run", f.Void);
        var filler = f.Member(concrete, "Run", f.Void);
        var reader = f.Member(concrete, "Peek", f.Void);
        var signatures = reads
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
    [InlineData("projected Reset")]
    [InlineData("projected Dispose")]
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
                concrete.BaseAbstractTypes.Add(new AbstractType("IEnumerator<>", "Standard", new Scope(null), null, null));
                var callbackName = shape["projected ".Length..];
                var overload = f.Member(concrete, callbackName, f.Void);
                overload.TypeParametersList.Add(new TypeParameter("T", 0, overload.Scope, concrete) { DeclaringMethod = overload });
                var callback = f.Member(concrete, callbackName, f.Void);
                members[callback] = Reads(block);
                filler = new SlotMember(callback);
                break;
        }

        var signatures = new Lazy<Signatures>(() => new Signatures(members, getter, setter));
        var judged = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var finding = Assert.Single(ContextAnalyzer.NativeFillFindings(concrete, f.Built.Interner, signatures, judged));

        AssertNames(finding, filler.DeclarationNode, filler.Name, filler.Name, reader.Name);
        Assert.Empty(ContextAnalyzer.NativeFillFindings(concrete, f.Built.Interner, signatures, judged));
    }

    [Theory]
    [InlineData("Reset")]
    [InlineData("Dispose")]
    public void GenericEnumeratorMethodMayReadOwnedContext(string name)
    {
        var concrete = f.Source("Enumerator", null);
        concrete.BaseAbstractTypes.Add(new AbstractType("IEnumerator<>", "Standard", new Scope(null), null, null));
        var method = f.Member(concrete, name, f.Void);
        method.TypeParametersList.Add(new TypeParameter("T", 0, method.Scope, concrete) { DeclaringMethod = method });
        var reader = f.Member(concrete, "ReadTicket", f.Void);
        var signatures = new Lazy<Signatures>(() => new Signatures(
            new Dictionary<object, MemberSignature> { [method] = Reads(reader) },
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>()));

        Assert.Empty(ContextAnalyzer.NativeFillFindings(concrete, f.Built.Interner, signatures, []));
    }

    [Theory]
    [InlineData("Reset", Accessibility.Private)]
    [InlineData("Reset", Accessibility.Public)]
    [InlineData("Dispose", Accessibility.Private)]
    [InlineData("Dispose", Accessibility.Public)]
    public void OnlyAPublicBaseMethodFillsTheProjectedEnumeratorSlot(string name, Accessibility accessibility)
    {
        var ancestor = f.Source("Base", null);
        var callback = f.Member(ancestor, name, f.Void, access: accessibility);
        var reader = f.Member(ancestor, "ReadTicket", f.Void);
        var concrete = f.Source("Enumerator", ancestor);
        concrete.BaseAbstractTypes.Add(new AbstractType("IEnumerator<>", "Standard", new Scope(null), null, null));
        var signatures = new Lazy<Signatures>(() => new Signatures(
            new Dictionary<object, MemberSignature> { [callback] = Reads(reader) },
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>()));
        var findings = ContextAnalyzer.NativeFillFindings(concrete, f.Built.Interner, signatures, []).ToList();

        if(accessibility == Accessibility.Public)
        {
            AssertNames(Assert.Single(findings), callback.DeclarationNode, name, name, reader.Name);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Theory]
    [InlineData("Reset", false)]
    [InlineData("Reset", true)]
    [InlineData("Dispose", false)]
    [InlineData("Dispose", true)]
    public void ASeparateInterfaceMappingDoesNotFillTheProjectedEnumeratorSlot(string name, bool callbackReads)
    {
        var concrete = f.Source("Enumerator", null);
        concrete.BaseAbstractTypes.Add(new AbstractType("IEnumerator<>", "Standard", new Scope(null), null, null));
        var contract = new AbstractType("IAlternate", "Probe", new Scope(null), null, null);
        var slot = f.Member(contract, name, f.Void);
        var mapped = f.Member(concrete, name + "Other", f.Void);
        var callback = f.Member(concrete, name, f.Void);
        var reader = f.Member(concrete, "ReadTicket", f.Void);
        concrete.ConformancesList.Add(new ConformanceDeclaration(
            concrete, contract, "Probe", [new MethodMapping(mapped, slot, contract)], [], HandBuiltModel.Node()));
        var signatures = new Lazy<Signatures>(() => new Signatures(
            new Dictionary<object, MemberSignature> { [callbackReads ? callback : mapped] = Reads(reader) },
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>()));
        var findings = ContextAnalyzer.NativeFillFindings(concrete, f.Built.Interner, signatures, []).ToList();

        if(callbackReads)
        {
            AssertNames(Assert.Single(findings), callback.DeclarationNode, name, name, reader.Name);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Theory]
    [InlineData("Reset", false)]
    [InlineData("Reset", true)]
    [InlineData("Dispose", false)]
    [InlineData("Dispose", true)]
    public void AMappingOntoTheDotNetInterfaceDisplacesTheProjectedCallback(string name, bool callbackReads)
    {
        var concrete = f.Source("Enumerator", null);
        concrete.BaseAbstractTypes.Add(new AbstractType("IEnumerator<>", "Standard", new Scope(null), null, null));
        var contract = new AbstractType(
            name == "Dispose" ? "IDisposable" : "IEnumerator", name == "Dispose" ? "System" : "System.Collections", new Scope(null), null, null)
        {
            Assembly = MistAssembly.Ambient,
        };
        var slot = f.Member(contract, name, f.Void);
        var mapped = f.Member(concrete, "Finish", f.Void);
        var callback = f.Member(concrete, name, f.Void);
        var reader = f.Member(concrete, "ReadTicket", f.Void);
        concrete.ConformancesList.Add(new ConformanceDeclaration(
            concrete, contract, "Probe", [new MethodMapping(mapped, slot, contract)], [], HandBuiltModel.Node()));
        var signatures = new Lazy<Signatures>(() => new Signatures(
            new Dictionary<object, MemberSignature> { [callbackReads ? callback : mapped] = Reads(reader) },
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>()));
        var findings = ContextAnalyzer.NativeFillFindings(concrete, f.Built.Interner, signatures, []).ToList();

        if(callbackReads)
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
    [InlineData(false)]
    [InlineData(true)]
    public void AStructAnswersTheProjectedDisposeFromItsFlattenedBaseOnlyWhenItConformsItself(bool derivedConforms)
    {
        var contract = new AbstractType("IEnumerator<>", "Standard", new Scope(null), null, null);
        var ancestor = f.SourceStruct("BaseS", null);
        var dispose = f.Member(ancestor, "Dispose", f.Void);
        var reader = f.Member(ancestor, "ReadTicket", f.Void);
        var concrete = f.SourceStruct("Counter", ancestor);
        (derivedConforms ? concrete : ancestor).BaseAbstractTypes.Add(contract);
        var signatures = new Lazy<Signatures>(() => new Signatures(
            new Dictionary<object, MemberSignature> { [dispose] = Reads(reader) },
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>()));
        var findings = ContextAnalyzer.NativeFillFindings(concrete, f.Built.Interner, signatures, []).ToList();

        if(derivedConforms)
        {
            AssertNames(Assert.Single(findings), dispose.DeclarationNode, "Dispose", "Dispose", reader.Name);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Theory]
    [InlineData("Reset", false)]
    [InlineData("Reset", true)]
    [InlineData("Dispose", false)]
    [InlineData("Dispose", true)]
    public void AReadingDerivedMethodFillsTheSlotOnlyWhenItReimplementsTheEnumerator(string name, bool reimplements)
    {
        var contract = new AbstractType("IEnumerator<>", "Standard", new Scope(null), null, null);
        var ancestor = f.Source("Base", null);
        ancestor.BaseAbstractTypes.Add(contract);
        var concrete = f.Source("Enumerator", ancestor);

        if(reimplements)
        {
            concrete.BaseAbstractTypes.Add(contract);
        }

        var callback = f.Member(concrete, name, f.Void);
        var reader = f.Member(concrete, "ReadTicket", f.Void);
        var signatures = new Lazy<Signatures>(() => new Signatures(
            new Dictionary<object, MemberSignature> { [callback] = Reads(reader) },
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>()));
        var findings = ContextAnalyzer.NativeFillFindings(concrete, f.Built.Interner, signatures, []).ToList();

        if(reimplements)
        {
            AssertNames(Assert.Single(findings), callback.DeclarationNode, name, name, reader.Name);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Theory]
    [InlineData("Reset", false)]
    [InlineData("Reset", true)]
    [InlineData("Dispose", false)]
    [InlineData("Dispose", true)]
    public void AReadingDefaultIsRefusedWhenRestatedAsTheProjectedCallback(string name, bool answered)
    {
        var contract = new AbstractType("ICallback", "Probe", new Scope(null), null, null);
        var fallback = new Method(name, f.Void, [], DeclarationFragments.Public)
        {
            DeclaringType = contract,
            Scope = new Scope(contract.Scope),
            DeclarationNode = HandBuiltModel.Node(10),
            Body = HandBuiltModel.Block(),
        };
        contract.MethodsList.Add(fallback);
        contract.BaseAbstractTypes.Add(new AbstractType("IEnumerator<>", "Standard", new Scope(null), null, null));
        var concrete = f.Source("Enumerator", null);
        concrete.BaseAbstractTypes.Add(contract);

        if(answered)
        {
            _ = f.Member(concrete, name, f.Void);
        }

        var reader = f.Member(concrete, "ReadTicket", f.Void);
        var signatures = new Lazy<Signatures>(() => new Signatures(
            new Dictionary<object, MemberSignature> { [fallback] = Reads(reader) },
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>()));
        var findings = ContextAnalyzer.NativeFillFindings(concrete, f.Built.Interner, signatures, []).ToList();

        if(answered)
        {
            Assert.Empty(findings);
        }
        else
        {
            AssertNames(Assert.Single(findings), fallback.DeclarationNode, name, name, reader.Name);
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