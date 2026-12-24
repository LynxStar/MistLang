using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    private readonly HashSet<MemberType> opened = [];

    /// <summary>
    /// Whether a class deriving from the closing fills the base's C# parameter with <c>dynamic</c> instead of the nominal view.
    /// A base that is handed a view of another closing takes it that way where some closing of it cannot have a copy: the other
    /// closings keep the one generic, and the parameter is <c>object</c> at run time, so no body may ask what it is.
    /// </summary>
    public static bool Opens(IMistType type)
    {
        return active is { opened.Count: > 0 } plan && CopiedBodies.Definition(TypeNameEmitter.Closed(type)) is { } declared && plan.opened.Contains(declared);
    }

    private IEnumerable<MemberType> OpenedBeyond(UnionSpecialization generic, ProgramModelClass model)
    {
        var added = CopiedBodies.Added(this, generic, opens: true);
        return !unbounded && added.Count > 0
            && !added.Any(entry => IsExtended(entry.Key, model) || AnswersClosedAbstract(entry.Key, model) || entry.Value.Exists(closing => CoincidesInCopy(entry.Key, closing, model)))
            && new CopiedBodies(model, this, generic, opens: true).KeepMeaning()
                ? added.Keys : [];
    }

    private sealed partial class CopiedBodies
    {
        public static Dictionary<MemberType, List<ConstructedType>> Added(UnionSpecialization plan, UnionSpecialization generic, bool opens)
        {
            var added = plan.types.Where(entry => !generic.types.ContainsKey(entry.Key));
            return opens
                ? added.Select(entry => (entry.Key, Value: entry.Value.FindAll(TypeParameterOccurrences.BearsUnknown))).Where(entry => entry.Value.Count > 0).ToDictionary(entry => entry.Key, entry => entry.Value)
                : added.ToDictionary();
        }

        private bool IsRespelledCopy(IMistType type)
        {
            return IsCopied(Definition(type)) && (!opens || TypeParameterOccurrences.BearsUnknown(type) || TypeParameterReach.Carried(type).Count > 0);
        }

        private bool KeepsOpened()
        {
            return !plan.methods.Keys.Any(IsCopied)
                && !ClosingWitnesses.Declared(model).SelectMany(parameter => parameter.ConstraintsList).OfType<TypeConstraint>().Any(constraint => MentionsCopy(constraint.ConstraintType))
                && copied.Keys.SelectMany(AndNested).All(HoldsNothingByParameter)
                && SourceBodies.Of(model).All(root => BodyWalker.DescendantsAndSelf(root.Root)
                    .All(node => !TestsCopy(node) && (!IsCopied(root.Owner) || !AsksParameter(node))));
        }

        private bool HoldsNothingByParameter(MemberType type)
        {
            return type is ConcreteType { BaseType: var written } concrete
                && !type.TypeParametersList.Exists(parameter => parameter.ConstraintsList.Count > 0)
                && (written is null || TypeParameterReach.Carried(written).Count == 0 || IsCopied(Definition(written)))
                && !concrete.FieldsList.Exists(field => field.Modifiers.IsStatic) && !type.PropertiesList.Exists(property => property.Modifiers.IsStatic)
                && !concrete.ConstructorsList.Exists(constructor => constructor.Modifiers.IsStatic);
        }

        private bool TestsCopy(object node)
        {
            return node switch
            {
                Pattern pattern => MentionsCopy(pattern.NarrowedType),
                AsExpression test => MentionsCopy(test.TargetType),
                _ => false,
            };
        }

        private static bool AsksParameter(object node)
        {
            return Stated(node).Any(isOpen) || node switch
            {
                Pattern pattern => isOpen(pattern.NarrowedType),
                AsExpression test => isOpen(test.TargetType),
                CastExpression cast => isOpen(cast.Type),
                TypeReferenceExpression reference => isOpen(reference.ReferencedType),
                DefaultExpression or NewExpression or ArrayCreationExpression or ArrayLiteralExpression => isOpen(((Expression)node).Type),
                _ => false,
            };

            static bool isOpen(IMistType type)
            {
                return TypeParameterReach.Carried(type).Count > 0;
            }
        }
    }
}