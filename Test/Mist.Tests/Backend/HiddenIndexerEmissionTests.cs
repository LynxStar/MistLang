using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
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
public sealed class HiddenIndexerEmissionTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    private readonly HandBuiltModel built = new();
    private readonly AbstractType child = new("IChild", "Probe", new Scope(null), null, null);
    private readonly Indexer selected;

    public HiddenIndexerEmissionTests()
    {
        var parent = new AbstractType("IParent", "Probe", new Scope(null), null, null);
        child.BaseAbstractTypes.Add(parent);
        selected = Indexer(parent, "Int32");
        _ = Indexer(child, "Int64");
    }

    [Fact]
    public void AnAbstractReceiverIsCastToTheParent()
    {
        using var relaying = HiddenSlotRelays.Enter();

        Assert.Equal("((IParent)held)[1]", Rendered(Element(child)));
        Assert.Equal("", Relays());
    }

    [Fact]
    public void AReferenceTypeParameterIsCastToTheParent()
    {
        using var relaying = HiddenSlotRelays.Enter();

        Assert.Equal("((IParent)held)[1]", Rendered(Element(Bounded(new KeywordConstraint(TypeParameterConstraintKind.Class)))));
    }

    [Fact]
    public void ATypeParameterIsViewedInPlaceSoAStructKeepsWhatItsIndexerWrites()
    {
        using var relaying = HiddenSlotRelays.Enter();
        var element = Element(Bounded());

        Assert.Equal("Hidden_Probe_IParent.Item0(ref held)[1]", Rendered(element));
        Assert.Equal("Hidden_Probe_IParent.Item0(ref held)[1] = 5",
            Rendered(new AssignmentExpression(HandBuiltModel.Node(), element, HandBuiltModel.Literal(built.Type("Int32"), 5L), element.Type)));
        Assert.Equal(
            """
            private static class Hidden_Probe_IParent
            {
                internal static ref Item0View<Self> Item0<Self>(ref Self receiver) where Self : IParent => ref System.Runtime.CompilerServices.Unsafe.As<Self, Item0View<Self>>(ref receiver);
                internal struct Item0View<Self> where Self : IParent
                {
                    private Self receiver;
                    public int this[int at] { get => receiver[at]; set => receiver[at] = value; }
                }
            }
            """, Relays());
    }

    [Fact]
    public void AnAccessAnAwaitSplitsCallsTheAccessorsWithTheReceiversOwnLocation()
    {
        using var relaying = HiddenSlotRelays.Enter();
        var element = Element(Bounded());
        var later = new Method("Later", element.Type, [], Public with { IsStatic = true }) { DeclaringType = HandBuiltModel.Class("Program") };
        var awaited = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), later), [], element.Type, later, null);
        built.Model.TaskDrops.RecordDrop(later);
        using var promoting = AsyncPromotion.Enter(built.Model);

        Assert.Equal("Hidden_Probe_IParent.Set0(ref held, 1, await Later())", Rendered(new AssignmentExpression(HandBuiltModel.Node(), element, awaited, element.Type)));
        Assert.Contains("static int Set0<Self>(ref Self receiver, int at, int value) where Self : IParent => receiver[at] = value;", Relays(), StringComparison.Ordinal);
    }

    private static string Relays()
    {
        var writer = new CSharpWriter();
        HiddenSlotRelays.Emit(writer);
        return writer.ToString().Replace("\u01c0", "", StringComparison.Ordinal).Trim();
    }

    private static string Rendered(Expression expression)
    {
        return BodyEmitter.Render(expression, new DiagnosticBag()).Replace("\u01c0", "", StringComparison.Ordinal);
    }

    private TypeParameter Bounded(params TypeParameterConstraint[] constraints)
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), declaringType: null);
        parameter.ConstraintsList.AddRange([.. constraints, new TypeConstraint(child)]);
        return parameter;
    }

    private Indexer Indexer(AbstractType owner, string index)
    {
        var indexer = new Indexer(built.Type("Int32"), [new Parameter("at", built.Type(index))], Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor(),
            Setter = new PropertyAccessor(),
        };
        owner.IndexersList.Add(indexer);
        return indexer;
    }

    private IndexExpression Element(IMistType receiver)
    {
        return new IndexExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", receiver)),
            HandBuiltModel.Literal(built.Type("Int32"), 1L), selected.Type)
        { Indexer = selected };
    }
}