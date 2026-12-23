using System.Text.RegularExpressions;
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
        BodyEmitter.ResetTemporaries();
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

        Assert.Equal("Hidden_Probe_IParent.Item0(ref Hidden_Probe_IParent.Held1(ref held, out var __e1))[1]", Rendered(element));
        Assert.Equal("Hidden_Probe_IParent.Item0(ref Hidden_Probe_IParent.Held1(ref held, out var __e2))[1] = 5",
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
                internal static ref Self Held1<Self>(ref Self receiver, [System.Diagnostics.CodeAnalysis.UnscopedRef] out Self held) where Self : allows ref struct
                {
                    held = typeof(Self).IsValueType ? default! : receiver;
                    if(typeof(Self).IsValueType)
                    {
                        return ref receiver;
                    }
                    return ref held;
                }
            }
            """, Relays());
    }

    [Fact]
    public void ALoopsOwnVariableIsViewedInPlace()
    {
        using var relaying = HiddenSlotRelays.Enter();
        var each = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("each", Bounded()) { IsReadonly = true });

        Assert.Contains("Held1(ref System.Runtime.CompilerServices.Unsafe.AsRef(in each), out var", Rendered(Element(each)), StringComparison.Ordinal);
    }

    [Fact]
    public void AnAccessAnAwaitSplitsCallsTheAccessorsWithTheReceiversOwnLocation()
    {
        using var relaying = HiddenSlotRelays.Enter();
        var element = Element(Bounded());
        var awaited = Awaited(element.Type);
        using var promoting = AsyncPromotion.Enter(built.Model);

        Assert.Equal("Hidden_Probe_IParent.Set0(true, ref held, (held is var __e2 ? __e2 : default!), 1, await Later())", Rendered(new AssignmentExpression(HandBuiltModel.Node(), element, awaited, element.Type)));
        Assert.Contains("static int Set0<Self>(bool bound, ref readonly Self receiver, Self held, int at, int value) where Self : IParent => "
            + "(typeof(Self).IsValueType ? ref System.Runtime.CompilerServices.Unsafe.AsRef(in receiver) : ref System.Runtime.CompilerServices.Unsafe.AsRef(in held))[at] = value;",
            Relays(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AChangeAnAwaitSplitsEvaluatesItsReceiverAndIndexOnce(bool isCoalescing)
    {
        using var relaying = HiddenSlotRelays.Enter();
        var bounded = Bounded();
        var cell = HandBuiltModel.Class("Cell");
        var field = new Field("Value", bounded, OwnershipKind.Owned, default) { DeclaringType = cell };
        var get = new Method("Get", cell, [], Public with { IsStatic = true }) { DeclaringType = HandBuiltModel.Class("Program") };
        var got = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), get), [], cell, get, null);
        var element = Element(new MemberAccessExpression(HandBuiltModel.Node(), got, "Value", bounded, member: new FieldResult(field, cell, [])));
        var awaited = Awaited(element.Type);
        using var promoting = AsyncPromotion.Enter(built.Model);

        var written = Rendered(isCoalescing
            ? new AssignmentExpression(HandBuiltModel.Node(), element, awaited, element.Type, isCoalescing: true)
            : new CompoundAssignmentExpression(HandBuiltModel.Node(), element, BinaryOperatorKind.Add, awaited, element.Type, null, IncrementForm.None));

        _ = Assert.Single(Regex.Matches(written, @"\bGet\(\)"));
        Assert.Matches(@"Set\d\(true, ref (__e\d+)\.Value, __e\d+, __e\d+, ", written);
        Assert.DoesNotContain("=>", written, StringComparison.Ordinal);
    }

    private InvocationExpression Awaited(IMistType type)
    {
        var later = new Method("Later", type, [], Public with { IsStatic = true }) { DeclaringType = HandBuiltModel.Class("Program") };
        built.Model.TaskDrops.RecordDrop(later);
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), later), [], type, later, null);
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
        return Element(new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", receiver)));
    }

    private IndexExpression Element(Expression receiver)
    {
        return new IndexExpression(HandBuiltModel.Node(), receiver,
            HandBuiltModel.Literal(built.Type("Int32"), 1L), selected.Type)
        { Indexer = selected };
    }
}