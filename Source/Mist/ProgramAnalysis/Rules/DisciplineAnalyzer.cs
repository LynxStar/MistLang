using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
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
        var refused = new HashSet<(ConcreteType Declaration, string? Slot)>();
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
                JudgeContainer(context, concrete, refused);
                JudgeStaticOwned(context, concrete);
            }

            if(type is ClassType derived)
            {
                JudgeBase(context, derived, refused);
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

    internal static (ClassType Parent, string Reason)? BaseRefusal(ClassType derived, Func<Method, ThisTier> receiverLevel)
    {
        if(((derived.BaseType as ConstructedType)?.Definition ?? derived.BaseType) is not ClassType { IsIntrinsic: false, Modifiers.IsClrProjected: false } parent)
        {
            return null;
        }

        var baseType = derived.BaseType!;
        var derivedSlot = OwnedTypes.ProjectionOrigin(derived);
        var parentSlot = OwnedTypes.ProjectionOrigin(baseType);
        var derivedSometimesRequiresDrop = derivedSlot is not null && !requiresDrop(derived, false) && requiresDrop(derived, true);
        var parentSometimesRequiresDrop = parentSlot is not null && !requiresDrop(baseType, false) && requiresDrop(baseType, true);
        if(derivedSometimesRequiresDrop && parentSometimesRequiresDrop && !ReferenceEquals(derivedSlot, parentSlot))
        {
            return (parent, "the class and its base could have different drop obligations for independent type arguments");
        }

        bool? conflict(bool admitLinear)
        {
            var owes = requiresDrop(derived, admitLinear);
            return owes == requiresDrop(baseType, admitLinear) ? null : owes;
        }

        if((conflict(false) ?? conflict(true)) is { } derivedOwes)
        {
            return (parent, derivedOwes
                ? "a value held as its base is not dropped at the end of its scope, so the drop it owes would never run"
                : "a value of it is not dropped at the end of its scope, so the fields its base must drop would never be released");
        }

        if(derived.Discipline == SubstructuralDiscipline.Affine && OwnedTypes.DisciplineOf(baseType) == SubstructuralDiscipline.None
            && OwnedDeclarations.IsOwned(parent) && OwnedTypes.Declarations(parent).Select(OwnedTypes.DeclaredDrop).OfType<Method>().Any(drop => receiverLevel(drop) != ThisTier.Owned))
        {
            return (parent, "the base permits repeated calls to Drop() on the same value, but an affine value may be dropped at most once");
        }

        return null;

        static bool requiresDrop(IMistType type, bool admitLinear)
        {
            var discipline = ClassType.DisciplineArgument(type) is { } slot
                ? OwnedTypes.DisciplineOf(slot, admitLinear) : OwnedTypes.Substructural(type);
            return discipline is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Relevant;
        }
    }

    private static void JudgeBase(AnalysisContext context, ClassType derived, HashSet<(ConcreteType Declaration, string? Slot)> refused)
    {
        var declaration = derived.ProjectionSource ?? derived;
        if(Declarations.NodeOf(derived) is not { } node || BaseRefusal(derived, drop => OwnershipResults.Of(context).Signatures.Of(drop).Level) is not { } refusal
            || !refused.Add((declaration, null)))
        {
            return;
        }

        var clones = context.Model.Clones;
        var kind = Kind(derived, clones);
        context.Report(
            ProgramAnalysisDiagnostics.BaseDropObligation, node, [],
            new EnumValue(char.ToUpperInvariant(kind[0]) + kind[1..]), DiagnosticSnapshot.Type(declaration, declaration.Name), new EnumValue(Kind(derived.BaseType!, clones)), DiagnosticSnapshot.Type(derived.BaseType!),
            new NameValue(refusal.Reason));
    }

    private static string Kind(IMistType type, CloneDerivation clones)
    {
        var discipline = OwnedTypes.Substructural(type);
        return discipline != SubstructuralDiscipline.None ? Display(discipline) : OwnedTypes.IsOwnedType(type, clones) ? "owned" : "ordinary";
    }

    private static void JudgeContainer(AnalysisContext context, ConcreteType container, HashSet<(ConcreteType Declaration, string? Slot)> refused)
    {
        var declaration = (container as ClassType)?.ProjectionSource ?? container;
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

            if(discipline != SubstructuralDiscipline.None && UnconstrainedStorage(slot.Type) is { } parameter && refused.Add((declaration, slot.Name)))
            {
                context.Report(
                    ProgramAnalysisDiagnostics.FieldTypeParameterUnconstrained, at, [],
                    new EnumValue(Capitalised(discipline)), DiagnosticSnapshot.Type(declaration, declaration.Name), new NameValue(slot.Name), new NameValue(parameter.Name), new EnumValue(Display(discipline)));
            }
            else if(FieldRefusal(discipline, slot.Type, OwnedTypes.ProjectionOrigin(container)) is { } refusal && refused.Add((declaration, slot.Name)))
            {
                context.Report(
                    ProgramAnalysisDiagnostics.FieldDisciplineContainment, at, [],
                    new EnumValue(Display(discipline)), DiagnosticSnapshot.Type(declaration, declaration.Name), new EnumValue(Display(refusal.Held)), new NameValue(slot.Name), new NameValue(refusal.Reason));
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
            TypeParameter parameter when OwnedTypes.DeclaredDiscipline(parameter) is null && !OwnedTypes.IsProjectedCompanion(parameter) => parameter,
            IQualifiedType { Ownership: OwnershipKind.Owned } owned => UnconstrainedStorage(owned.ReferentType),
            SpreadType spread => UnconstrainedStorage(spread.Operand),
            UnionType union => union.Constituents.Select(UnconstrainedStorage).FirstOrDefault(found => found is not null),
            ITupleType tuple => tuple.ElementTypes.Select(UnconstrainedStorage).FirstOrDefault(found => found is not null),
            _ when Indexability.ArrayElement(storage) is { } element => UnconstrainedStorage(element),
            _ => null,
        };
    }

    internal static (SubstructuralDiscipline Held, string Reason)? FieldRefusal(SubstructuralDiscipline container, IMistType type, TypeParameter? projection = null)
    {
        var refusal = check(container, false);
        if(refusal is null && projection is not null && container == SubstructuralDiscipline.Affine)
        {
            // Other parameters may strengthen to linear even when the projected slot stays affine.
            refusal = check(container, true, projection);
            container = SubstructuralDiscipline.Linear;
        }

        return refusal ?? check(container, true);

        (SubstructuralDiscipline, string)? check(SubstructuralDiscipline shell, bool admitLinear, TypeParameter? fixedSlot = null)
        {
            var held = OwnedTypes.DisciplineOf(type, admitLinear, fixedSlot);
            return Reason(shell, held, OwnedTypes.UndroppedTuple(type, admitLinear, fixedSlot)) is { } reason ? (held, reason) : null;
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