using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Types;

internal static class NewtypeConversions
{
    public static void Synthesize(ConcreteType clone, TypeInterner interner)
    {
        if(clone is not { CloneSource: { } root, CloneSourceType: { } sourceType })
        {
            return;
        }

        var plan = NewtypeConversionRules.Plan(clone, sourceType, new NewtypeEntities(sourceType, interner));

        switch(plan.Kind)
        {
            case NewtypeConversionKind.Wrapped:
                clone.FieldsList.Insert(0, new Field(
                    "Value",
                    root,
                    OwnershipKind.Unrestricted,
                    new MemberModifiers { Accessibility = Accessibility.Public, IsReadonly = true })
                {
                    DeclaringType = clone,
                });
                AddCopies(clone, plan.Itself!, sourceType, isImplicit: true);
                break;
            case NewtypeConversionKind.Copied:
                AddCopies(clone, plan.Itself!, sourceType, isImplicit: true);
                break;
            case NewtypeConversionKind.Cloned:
                AddClones(clone, plan, sourceType);
                break;
            case NewtypeConversionKind.Unheld:
                clone.UnheldCopy = new UnheldCopy(plan.Unheld!.Member, plan.Unheld.Renamed, plan.Unheld.Declared);
                break;
            default:
                break;
        }
    }

    /// <summary>
    /// A mutable class source whose <c>Clone</c> is derived converts by the same copy, run into the other type (newtypes
    /// Requirement 10, ownership-v2 Requirement 8.13): field for field, each owned field cloned. Synthesized once
    /// derivation is known, after the source's declared <c>Clone</c>, if any, has had its turn in <see cref="Synthesize"/>.
    /// </summary>
    public static void SynthesizeDerived(ConcreteType clone, TypeInterner interner)
    {
        if(clone is not { CloneSource: not null, CloneSourceType: { } sourceType })
        {
            return;
        }

        var plan = NewtypeConversionRules.PlanDerived(clone, sourceType, new NewtypeEntities(sourceType, interner));

        if(plan.Kind == NewtypeConversionKind.Derived)
        {
            AddCopies(clone, plan.Itself!, sourceType, isImplicit: false, derived: true);
        }
    }

    public static void Bind(ConcreteType clone, BuilderContext context)
    {
        foreach(var conversion in clone.CastOperatorsList.Where(castOperator => castOperator.ClonesThrough is not null))
        {
            var withheld = context.Diagnostics.Withhold(
                () => BodyBinder.BindBody(conversion.Body!, new BodyScope(conversion.Scope), conversion.TargetType, context));

            conversion.BindingFailure = withheld.Occurrences.FirstOrDefault(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
            withheld.Discard();
        }
    }

    public static bool IsCopyable(ConcreteType source)
    {
        return NewtypeConversionRules.IsCopyable(source);
    }

    private static void AddCopies(ConcreteType clone, IMistType itself, IMistType sourceType, bool isImplicit, bool derived = false)
    {
        clone.CastOperatorsList.Add(Copy(itself, sourceType, clone, isImplicit, derived));
        clone.CastOperatorsList.Add(Copy(sourceType, itself, clone, isImplicit: false, derived));
    }

    private static void AddClones(ConcreteType clone, NewtypeConversionPlan plan, IMistType sourceType)
    {
        var source = (ConcreteType)plan.Source!;
        var sourceScope = sourceType is ConstructedType construction ? new ConstructionScope(source.Scope, construction) : source.Scope;

        clone.CastOperatorsList.Add(Through((Method)plan.RenamedClone!, plan.Itself!, clone.Scope, sourceType, clone));
        clone.CastOperatorsList.Add(Through((Method)plan.SourceClone!, sourceType, sourceScope, plan.Itself!, clone));
    }

    private static CastOperator Through(Method cloneMethod, IMistType result, Scope resultScope, IMistType receiver, ConcreteType clone)
    {
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true };
        var within = new ConversionScope(new ReceiverScope(resultScope, receiver));

        var conversion = new CastOperator(result, new Parameter("value", receiver), isImplicit: false, modifiers)
        {
            Body = new Block(cloneMethod.Body!.Node),
            Scope = new MethodScope(within),
            DeclaringType = clone,
            ClonesThrough = cloneMethod,
        };

        within.Conversion = conversion;

        return conversion;
    }

    internal static CastOperator Copy(IMistType from, IMistType to, ConcreteType clone, bool isImplicit, bool derived = false)
    {
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true };

        return new CastOperator(to, new Parameter("value", from), isImplicit, modifiers)
        {
            DeclaringType = clone,
            CopiesClone = true,
            CopiesDerivedClone = derived,
        };
    }
}