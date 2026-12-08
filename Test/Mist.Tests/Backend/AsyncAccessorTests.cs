using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class AsyncAccessorTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void PromotionFollowsOnlyTheAccessorThatRuns(bool write)
    {
        var type = new HandBuiltModel().Type("Int32");
        var property = new Property("Size", type, default) { Getter = new(), Setter = new() };
        var read = new PropertyReferenceExpression(HandBuiltModel.Node(), property);
        Expression expression = write ? new AssignmentExpression(read.Node, read, HandBuiltModel.Literal(type, 1), type) : read;

        Assert.Same(write ? property.Setter : property.Getter, AsyncAccessors.Called(expression));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void OnlyAccessorsReachingASuspensionTakeTheAsyncShape(bool getterSuspends, bool setterSuspends)
    {
        var property = new Property("Value", HandBuiltModel.Class("Item"), default) { Getter = new(), Setter = new() };
        var suspending = new HashSet<object>();
        if(getterSuspends)
        {
            _ = suspending.Add(property.Getter);
        }

        if(setterSuspends)
        {
            _ = suspending.Add(property.Setter);
        }

        Assert.Equal(getterSuspends, AsyncAccessors.Applies(property.Getter, suspending));
        Assert.Equal(setterSuspends, AsyncAccessors.Applies(property.Setter, suspending));
        Assert.False(AsyncAccessors.Applies(null, suspending));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("ref return", "ref-returning")]
    [InlineData("struct", "struct receiver")]
    [InlineData("library", "library accessor")]
    [InlineData("abstract", "abstract accessor contract")]
    [InlineData("inherited", "inherited or implemented")]
    [InlineData("native", "inherited or implemented")]
    [InlineData("owned", "transfers an owned value")]
    [InlineData("stack property", "stack-bound property")]
    [InlineData("stack indexer", "indexer requiring stack-bound")]
    [InlineData("extension", "extension accessor")]
    public void IncompatibleAccessorContractsStopAtTheDeclaration(string form, string reason)
    {
        var f = new LifetimeFragments();
        var contract = new AbstractType("Readable", "Probe", null, null, null);
        MemberType owner = form switch
        {
            "struct" => HandBuiltModel.Struct("Counter"),
            "abstract" => contract,
            _ => HandBuiltModel.Class("Reader"),
        };
        var unit = new CompilationUnit { SourcePath = "reader.mist" };
        unit.Types.Add(owner);
        owner.Assembly = f.Model.Model.AddSelfAssembly("probe", isLibrary: form == "library");
        owner.Assembly.CompilationUnits.Add(unit);
        var node = HandBuiltModel.Node(15);
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public, IsRef = form == "ref return" };
        var accessor = new PropertyAccessor { ExpressionBody = f.Call(f.Risky) };
        var property = new Property("Size", form == "owned" ? f.Token : form == "stack property" ? f.Lease : f.Int32, modifiers)
        {
            DeclaringType = owner,
            DeclarationNode = node,
            Getter = form == "owned" ? null : accessor,
            Setter = form == "owned" ? accessor : null,
        };
        var indexer = new Indexer(f.Int32, [new Parameter("i", f.Lease)], modifiers)
        {
            DeclaringType = owner,
            DeclarationNode = node,
            Getter = accessor,
        };
        var extension = new ExtensionBlock("self", "Probe", owner.Scope, null) { ResolvedReceiverType = owner };
        if(form == "stack indexer")
        {
            owner.IndexersList.Add(indexer);
        }
        else if(form == "extension")
        {
            extension.PropertiesList.Add(property);
            unit.Extensions.Add(extension);
        }
        else
        {
            owner.PropertiesList.Add(property);
            if(form == "inherited")
            {
                owner.BaseAbstractTypes.Add(contract);
                contract.PropertiesList.Add(new Property("Size", f.Int32, modifiers) { DeclaringType = contract, Getter = new() });
            }
        }

        f.Model.Model.TaskDrops.RecordDrop(f.Risky);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        switch(form)
        {
            case "stack indexer":
                IndexerEmitter.Emit(indexer, false, false, writer, diagnostics);
                break;
            case "extension":
                var emitted = false;
                ExtensionBlockEmitter.Emit(extension, writer, diagnostics, ref emitted);
                break;
            case "native":
                Assert.True(AsyncAccessorEmitter.Refused(property, owner, modifiers, node, fillsNativeSlot: true, diagnostics));
                break;
            default:
                PropertyEmitter.Emit(property, false, false, writer, diagnostics);
                break;
        }

        var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(BackendDiagnostics.AsyncMemberPosition.Number, diagnostic.Number);
        Assert.Contains(reason, diagnostic.Message);
        Assert.Equal(15, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void SuspendedAccessorEmitsAnAwaitableMethodAndAnAwaitAtTheUse(bool indexed, bool setter)
    {
        var f = new LifetimeFragments();
        var owner = HandBuiltModel.Class("Reader");
        var unit = new CompilationUnit { SourcePath = "reader.mist" };
        unit.Types.Add(owner);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        var call = f.Call(f.Risky);
        f.Model.Model.TaskDrops.RecordDrop(f.Risky);
        var accessor = new PropertyAccessor { Body = HandBuiltModel.Block(setter ? LifetimeFragments.Run(call) : LifetimeFragments.Return(call)) };
        var property = new Property("Size", f.Int32, default) { DeclaringType = owner, Getter = setter ? null : accessor, Setter = setter ? accessor : null };
        var indexer = new Indexer(f.Int32, [new Parameter("i", f.Int32)], default) { DeclaringType = owner, Getter = property.Getter, Setter = property.Setter };
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        Expression target;
        if(indexed)
        {
            owner.IndexersList.Add(indexer);
            target = new IndexExpression(call.Node, LifetimeFragments.Ref(new LocalVariable("r", owner)), HandBuiltModel.Literal(f.Int32, 3), f.Int32) { Indexer = indexer };
        }
        else
        {
            owner.PropertiesList.Add(property);
            target = new PropertyReferenceExpression(call.Node, property);
        }

        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        if(indexed)
        {
            IndexerEmitter.Emit(indexer, false, false, writer, diagnostics);
        }
        else
        {
            PropertyEmitter.Emit(property, false, false, writer, diagnostics);
        }

        var use = setter ? new AssignmentExpression(call.Node, target, HandBuiltModel.Literal(f.Int32, 5), f.Int32) : target;
        BodyEmitter.EmitExpression(use, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var name = $"__{(setter ? "Set" : "Get")}_{(indexed ? "Item" : "Size")}_0";
        Assert.Contains($"Task<int> {name}(", writer.ToString());
        Assert.Contains($"await {(indexed ? "r." : "")}{name}({(indexed ? "3" : "")}{(indexed && setter ? ", " : "")}{(setter ? "5" : "")})", writer.ToString());
    }
}