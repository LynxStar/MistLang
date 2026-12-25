using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal static class RestrictedValueTypes
{
    public static bool Contains(IMistType type, CloneDerivation clones)
    {
        var visited = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);
        var expanding = new List<ConstructedType>();
        return visit(type);

        bool visit(IMistType candidate)
        {
            return visited.Add(candidate) && candidate switch
            {
                ConstructedType constructed => hasRestrictedArgument(constructed) || expand(constructed.Definition, constructed),
                ITupleType tuple => tuple.ElementTypes.Any(visit),
                UnionType union => union.Constituents.Any(visit),
                IFunctionType function => visit(function.ReturnType) || function.ParameterTypes.Any(visit),
                AnonymousType anonymous => anonymous.Fields.Any(field => visit(field.Type)),
                LiftedType { Value: TypePackValue pack } => pack.Elements.Any(visit),
                LiftedType lifted => visit(lifted.Type),
                RefinedType refined => visit(refined.BaseType),
                SpreadType spread => visit(spread.Operand),
                TypeParameter parameter => isRestricted(parameter) || parameter.ConstraintsList.OfType<TypeConstraint>().Any(bound => isRestrictedBound(bound.ConstraintType)),
                _ => expand(candidate, null),
            };
        }

        bool hasRestrictedArgument(ConstructedType constructed)
        {
            return constructed.TypeArguments.Any(visit)
                || (constructed.Enclosing is { } enclosing && hasRestrictedArgument(enclosing));
        }

        bool isRestricted(IMistType candidate)
        {
            return OwnedTypes.DisciplineOf(candidate) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine || OwnedTypes.IsOwnedValue(candidate, clones);
        }

        bool isRestrictedBound(IMistType bound)
        {
            var type = OwnedTypes.Unwrapped(bound);
            return type is TypeParameter
                ? visit(type)
                : OwnedTypes.IsOwnedType(type, clones) || OwnedTypes.DisciplineOf(type) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine;
        }

        bool expand(IMistType definition, ConstructedType? closing)
        {
            if(definition is ConcreteType && isRestricted(closing ?? definition))
            {
                return true;
            }

            if(closing is null)
            {
                return visitDeclaration(definition, TypeSubstitution.Empty);
            }

            // Recursive declarations can add layers to an argument without adding a new type to inspect.
            if(expanding.Exists(earlier => repeats(earlier, closing)))
            {
                return false;
            }

            expanding.Add(closing);
            var restricted = visitDeclaration(definition, TypeSubstitution.ForReceiver(closing));
            expanding.RemoveAt(expanding.Count - 1);
            return restricted;
        }

        bool visitDeclaration(IMistType definition, TypeSubstitution closing)
        {
            return definition switch
            {
                TypeAlias { AliasedType: { } target } => visitClosed(target),
                Newtype { SourceType: { } source } => visitClosed(source),
                ConcreteType concrete when concrete.Assembly.HasMistSource || CloneDerivation.IsInMist(concrete)
                    => InstanceStorage.Of(concrete).Any(slot => visitClosed(slot.Type))
                        || (concrete.BaseType is { } parent && visitClosed(parent))
                        || (concrete.CloneSourceType is { } source && visitClosed(source)),
                _ => false,
            };

            bool visitClosed(IMistType open)
            {
                return visit(closing.Apply(open, interner: null));
            }
        }

        bool repeats(ConstructedType earlier, ConstructedType later)
        {
            return ReferenceEquals(earlier.Definition, later.Definition)
                && earlier.TypeArguments.Count == later.TypeArguments.Count
                && earlier.TypeArguments.Zip(later.TypeArguments).All(pair =>
                    ClosedContainment.RepeatsArgument(pair.First, pair.Second)
                    && OwnedTypes.IsCopyable(pair.First, clones) == OwnedTypes.IsCopyable(pair.Second, clones))
                && (earlier.Enclosing, later.Enclosing) switch
                {
                    (null, null) => true,
                    ({ } first, { } second) => repeats(first, second),
                    _ => false,
                };
        }
    }
}