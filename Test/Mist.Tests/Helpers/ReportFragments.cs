using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed class ReportFragments
{
    private readonly Dictionary<LocalVariable, Holder> tiers = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, object> takers = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, object> declarations = new(ReferenceEqualityComparer.Instance);

    public ReportFragments()
    {
        Gauge = new ClassType("Gauge", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>());
        Inner = new Field("Inner", Gauge, OwnershipKind.Owned, default) { DeclarationNode = HandBuiltModel.Node() };
        V = new Field("V", Gauge, OwnershipKind.Unrestricted, default);
        Shapes = new Field("Shapes", new TupleType([new SpreadType(Gauge)]), OwnershipKind.Unrestricted, default);
        Engine = OwnedSlotFragments.Class("Engine", new MemberModifiers { IsOwned = true });
        Ticket = OwnedSlotFragments.Class("Ticket", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
    }

    public ClassType Gauge { get; }

    public Field Inner { get; }

    public Field V { get; }

    public Field Shapes { get; }

    public ClassType Engine { get; }

    public ClassType Ticket { get; }

    public Holder This { get; set; } = Holder.Borrowed;

    public LocalVariable Local(string name, Holder tier = Holder.Owner, int declaredAt = 0, IMistType? type = null)
    {
        var local = new LocalVariable(name, type ?? Gauge) { DeclarationNode = declaredAt == 0 ? null : HandBuiltModel.Node(declaredAt) };
        tiers[local] = tier;
        return local;
    }

    public static LocalReferenceExpression Ref(LocalVariable local, int at = 1)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(at), local);
    }

    public void Takes(object taker, params object[] taken)
    {
        foreach(var node in taken)
        {
            takers[node] = taker;
        }
    }

    public void Declares(object declaring, LocalVariable local)
    {
        declarations[local] = declaring;
    }

    public BodyView View()
    {
        return new BodyView(local => tiers.GetValueOrDefault(local, Holder.Owner), This, node => takers.GetValueOrDefault(node), Signatures.Empty, new CloneDerivation([]))
        {
            DeclarationOf = local => declarations.GetValueOrDefault(local),
        };
    }

    public static Use Use(Place place, UseAction action, object at, Holder holder = Holder.Owner, UseRole role = UseRole.Operand, object? made = null)
    {
        return new Use(place, holder, action, at, Role: role, For: made);
    }

    public static Place Under(object root, params object[] path)
    {
        return new Place(root, [.. path]);
    }

    public static Finding Single(Refusal refusal, BodyView view, FlowStep? step = null)
    {
        return Assert.Single(OwnershipReports.Of(step ?? new FlowStep(FlowStepKind.Evaluate, refusal.Use.At), new StepRefusals([refusal], []), view));
    }

    public static Finding Single(RowRefusal row, BodyView view)
    {
        return Assert.Single(OwnershipReports.Of(new FlowStep(FlowStepKind.Evaluate, row.At), new StepRefusals([], [row]), view));
    }

    public static void Pinned(Action report, string descriptor)
    {
        var missing = Assert.Throws<NotSupportedException>(report);

        Assert.Contains(descriptor, missing.Message, StringComparison.Ordinal);
    }

    public static void Unreported(Action report, string closest)
    {
        var missing = Assert.Throws<NotSupportedException>(report);

        Assert.Contains("no descriptor in the catalogue", missing.Message, StringComparison.Ordinal);
        Assert.Contains(closest, missing.Message, StringComparison.Ordinal);
    }

    public static string[] Args(Finding finding)
    {
        return [.. finding.Args.Select(Shown)];
    }

    private static string Shown(SlotValue value)
    {
        return value switch
        {
            NameValue name => name.Name,
            EnumValue token => token.Token,
            TextValue text => text.Text,
            TypeValue type => type.Spelling,
            OptionalValue { Value: null } => "(none)",
            OptionalValue { Value: { } some } => Shown(some),
            _ => value.ToString(),
        };
    }
}