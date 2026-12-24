using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnknownExtendedReceiverTests
{
    private readonly QualifiedFixture shape = new();
    private readonly ClassType list;
    private readonly ExtensionBlock block;
    private readonly TypeParameter element;

    public UnknownExtendedReceiverTests()
    {
        list = shape.Fragment.Class("List");
        _ = DeclarationFragments.Parameter(list, list.Scope, "T");
        block = new ExtensionBlock("self", "System.Linq", new Scope(null), null) { CarrierName = "Enumerable" };
        element = new TypeParameter("TSource", 0, block.Scope, null);
    }

    [Theory]
    [InlineData("unknown", "System.Linq.Enumerable.Count<object>(System.Linq.Enumerable.Cast<object>((System.Collections.IEnumerable)view))")]
    [InlineData("view", "System.Linq.Enumerable.Count<dynamic>(System.Linq.Enumerable.Cast<dynamic>((System.Collections.IEnumerable)view))")]
    [InlineData("other", "System.Linq.Enumerable.Count(view)")]
    [InlineData("known", "System.Linq.Enumerable.Count((IPlain)view)")]
    public void AViewReachesADotNetExtensionThroughItsClass(string taken, string expected)
    {
        IMistType closed = taken == "view" ? new ConstructedType(list, [UnknownType.Instance]) : UnknownType.Instance;
        var sequence = taken == "other" ? shape.Fragment.Abstract("ILookup") : Sequence();
        if(taken == "other")
        {
            sequence.TypeParametersList.Add(new TypeParameter("E", 0, sequence.Scope, sequence));
        }

        var call = taken == "known" ? Call(shape.Fragment.Abstract("IPlain"), null) : Call(new ConstructedType(sequence, [element]), closed);

        Assert.Equal(expected, BodyEmitter.Render(call, new DiagnosticBag()));
    }

    [Fact]
    public void ATupleOfASequenceIsReadAsTheTypeTheCallerSpells()
    {
        var pair = new TupleType([UnknownType.Instance, shape.Integer]);

        Assert.Equal(
            "System.Linq.Enumerable.Select(System.Linq.Enumerable.Cast<dynamic>((System.Collections.IEnumerable)view), __part0 => "
                + UnknownEntries.Read("__part0", pair, depth: 1) + ")",
            UnknownEntries.EnterExtended("view", new ConstructedType(Sequence(), [pair])));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnExtensionOfAnAbsentableViewIsCalledOnItsClass(bool viewed)
    {
        IMistType closed = viewed ? UnknownType.Instance : shape.Text;
        var optional = new UnionType([new ConstructedType(list, [closed]), shape.Fragment.Built.Type("Void")]);

        Assert.Equal(viewed, BodyEmitter.NeedsConditionalBranch(Call(new ConstructedType(Sequence(), [element]), closed, optional)));
    }

    private static AbstractType Sequence()
    {
        var sequence = new AbstractType("IEnumerable<>", "Standard", new Scope(null), null, null);
        sequence.TypeParametersList.Add(new TypeParameter("T", 0, sequence.Scope, sequence));
        return sequence;
    }

    private InvocationExpression Call(IMistType taken, IMistType? closed, IMistType? receiver = null)
    {
        block.ResolvedReceiverType = taken;
        if(closed is not null)
        {
            block.TypeParametersList.Add(element);
        }

        var method = new Method("Count", shape.Integer, [], new MemberModifiers { IsClrProjected = true })
        {
            ClrReceiver = default(ParameterModifier),
            DeclaringBlock = block,
            ClosedBlock = block,
            BlockClosing = closed is null ? TypeSubstitution.Empty : TypeSubstitution.ForParameters([element], [closed]),
        };
        var view = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("view", receiver ?? new ConstructedType(list, [UnknownType.Instance])));
        var access = new MemberAccessExpression(HandBuiltModel.Node(), view, "Count", shape.Integer, isConditional: receiver is not null);
        return new InvocationExpression(HandBuiltModel.Node(), access, [], shape.Integer, method, []);
    }
}