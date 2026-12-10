using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class DisciplineAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        foreach(var type in context.Types)
        {
            switch(type)
            {
                case AbstractType { Modifiers.IsOwned: true } abstractType when Declarations.NodeOf(abstractType) is { } node:
                    context.Report(ProgramAnalysisDiagnostics.OwnedAbstract, node, [], DiagnosticSnapshot.Type(abstractType, abstractType.Name));
                    break;

                case ClassType { Modifiers.IsRef: true } refClass when Declarations.NodeOf(refClass) is { } node:
                    context.Report(ProgramAnalysisDiagnostics.RefOnClass, node, [], DiagnosticSnapshot.Type(refClass, refClass.Name));
                    break;
            }

            if(type is ConcreteType concrete)
            {
                JudgeContainer(context, concrete);
                JudgeStaticOwned(context, concrete);
            }

            if(type is ClassType derived)
            {
                JudgeBase(context, derived);
            }
        }

        ClosedContainment.Judge(context);
    }

    internal static bool StaticOwned(Field field, CloneDerivation clones)
    {
        return field.Modifiers.IsStatic && (field.Ownership == OwnershipKind.Owned || field.Modifiers.IsOwned || OwnedTypes.IsOwnedValue(field.Type, clones));
    }

    internal static bool StaticOwned(Property property, CloneDerivation clones)
    {
        return property is { Modifiers.IsStatic: true, Modifiers.IsIntrinsic: false, HasBackingStorage: true }
            && !ComputedPropertyDecision.IsComputed(property) && OwnedTypes.IsOwnedValue(property.Type, clones);
    }

    private static void JudgeStaticOwned(AnalysisContext context, ConcreteType declaring)
    {
        var clones = context.Model.Clones;
        var fields = declaring.FieldsList.Where(field => StaticOwned(field, clones)).Select(field => (field.Name, field.DeclarationNode));
        var properties = declaring.PropertiesList.Where(property => StaticOwned(property, clones)).Select(property => (property.Name, property.DeclarationNode));

        foreach(var (name, node) in fields.Concat(properties))
        {
            if((node ?? Declarations.NodeOf(declaring)) is { } at)
            {
                context.Report(ProgramAnalysisDiagnostics.StaticOwnedField, at, [], new NameValue(name), DiagnosticSnapshot.Type(declaring, declaring.Name));
            }
        }
    }

    internal static ClassType? ObligationDiffers(ClassType derived, IMistType? parent)
    {
        return ((parent as ConstructedType)?.Definition ?? parent) is ClassType { IsIntrinsic: false, Modifiers.IsClrProjected: false } definition
            && Obliged(derived) != Obliged(definition) ? definition : null;
    }

    private static void JudgeBase(AnalysisContext context, ClassType derived)
    {
        if(ObligationDiffers(derived, derived.BaseType) is not { } parent || Declarations.NodeOf(derived) is not { } node)
        {
            return;
        }

        var clones = context.Model.Clones;
        var kind = Kind(derived, clones);
        context.Report(
            ProgramAnalysisDiagnostics.BaseDropObligation, node, [],
            new EnumValue(char.ToUpperInvariant(kind[0]) + kind[1..]), DiagnosticSnapshot.Type(derived, derived.Name), new EnumValue(Kind(parent, clones)), DiagnosticSnapshot.Type(parent, parent.Name),
            new NameValue(Obliged(derived)
                ? "a value held as its base is not dropped at the end of its scope, so the drop it owes would never run"
                : "a value of it is not dropped at the end of its scope, so the fields its base must drop would never be released"));
    }

    private static bool Obliged(ConcreteType type)
    {
        return type.Discipline is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Relevant;
    }

    private static string Kind(ConcreteType type, CloneDerivation clones)
    {
        return type.Discipline != SubstructuralDiscipline.None ? Display(type.Discipline) : OwnedTypes.IsOwnedType(type, clones) ? "owned" : "ordinary";
    }

    private static void JudgeContainer(AnalysisContext context, ConcreteType container)
    {
        var node = Declarations.NodeOf(container);
        var discipline = container.Discipline;

        if(node is not null && discipline != SubstructuralDiscipline.None && container.Modifiers.IsOwned)
        {
            context.Report(
                ProgramAnalysisDiagnostics.ConflictingDiscipline, node, [], new NameValue(container.Name), new EnumValue($"'{Display(discipline)}'"),
                new NameValue(discipline == SubstructuralDiscipline.Relevant ? "a relevant value is aliasable" : $"'{Display(discipline)}' already implies 'owned'"));
        }

        foreach(var slot in InstanceStorage.Of(container))
        {
            if((slot.DeclarationNode ?? node) is not { } at)
            {
                continue;
            }

            if(discipline != SubstructuralDiscipline.None && UnconstrainedStorage(slot.Type) is { } parameter)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.FieldTypeParameterUnconstrained, at, [],
                    new EnumValue(Capitalised(discipline)), DiagnosticSnapshot.Type(container, container.Name), new NameValue(slot.Name), new NameValue(parameter.Name), new EnumValue(Display(discipline)));
            }
            else if(FieldRefusal(discipline, slot.Type) is { } refusal)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.FieldDisciplineContainment, at, [],
                    new EnumValue(Display(discipline)), DiagnosticSnapshot.Type(container, container.Name), new EnumValue(Display(refusal.Held)), new NameValue(slot.Name), new NameValue(refusal.Reason));
            }
        }
    }

    internal static string? Reason(SubstructuralDiscipline container, SubstructuralDiscipline held, bool undroppedTuple = false)
    {
        var reason = (container, held) switch
        {
            (_, SubstructuralDiscipline.None) => null,
            (SubstructuralDiscipline.Linear, SubstructuralDiscipline.Relevant) => "a relevant value is aliasable, and a linear container holds only what has one holder",
            (SubstructuralDiscipline.Linear, _) => null,
            (SubstructuralDiscipline.Affine, SubstructuralDiscipline.Affine) => null,
            (SubstructuralDiscipline.Affine, _) => "the container may never be dropped, which the field's discipline does not allow",
            (SubstructuralDiscipline.Relevant, SubstructuralDiscipline.Relevant) => null,
            (SubstructuralDiscipline.Relevant, _) => "the container may be dropped more than once, which the field's discipline does not allow",
            _ => "the container has no substructural discipline and cannot guarantee the field's",
        };

        return reason ?? (undroppedTuple ? $"nothing drops a tuple by its members, so its {Display(held)} member would never be dropped" : null);
    }

    internal static TypeParameter? UnconstrainedStorage(IMistType type)
    {
        var storage = OwnedTypes.Unwrapped(type);
        return storage switch
        {
            TypeParameter parameter when OwnedTypes.DeclaredDiscipline(parameter) is null => parameter,
            IQualifiedType { Ownership: OwnershipKind.Owned } owned => UnconstrainedStorage(owned.ReferentType),
            SpreadType spread => UnconstrainedStorage(spread.Operand),
            UnionType union => union.Constituents.Select(UnconstrainedStorage).FirstOrDefault(found => found is not null),
            ITupleType tuple => tuple.ElementTypes.Select(UnconstrainedStorage).FirstOrDefault(found => found is not null),
            _ when Indexability.ArrayElement(storage) is { } element => UnconstrainedStorage(element),
            _ => null,
        };
    }

    internal static (SubstructuralDiscipline Held, string Reason)? FieldRefusal(SubstructuralDiscipline container, IMistType type)
    {
        // A broad discipline bound can only strengthen to linear. Across a union, tuple or owning array,
        // any such strengthening either leaves the aggregate unchanged or makes it linear.
        return refusal(admitLinearArgument: false) ?? refusal(admitLinearArgument: true);

        (SubstructuralDiscipline, string)? refusal(bool admitLinearArgument)
        {
            var held = OwnedTypes.DisciplineOf(type, admitLinearArgument);
            return Reason(container, held, OwnedTypes.UndroppedTuple(type, admitLinearArgument)) is { } reason ? (held, reason) : null;
        }
    }

    internal static string Display(SubstructuralDiscipline discipline)
    {
        return discipline switch
        {
            SubstructuralDiscipline.Linear => "linear",
            SubstructuralDiscipline.Affine => "affine",
            SubstructuralDiscipline.Relevant => "relevant",
            _ => "no discipline",
        };
    }

    internal static string Capitalised(SubstructuralDiscipline discipline)
    {
        var name = Display(discipline);
        return char.ToUpperInvariant(name[0]) + name[1..];
    }
}