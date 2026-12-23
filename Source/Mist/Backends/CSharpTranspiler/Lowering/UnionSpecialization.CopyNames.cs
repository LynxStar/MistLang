using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    private sealed partial class CopiedBodies
    {
        private readonly Dictionary<IMistType, bool> mentions = new(ReferenceEqualityComparer.Instance);

        /// <summary>
        /// Whether the program could write the C# name of a copied class, which a type is named by at run time: an object of the
        /// class, an object of a type closed over it, or the type itself. An abstract or a base closed over it, a type argument
        /// and a type that fills an associated type reach a body that can create such an object.
        /// </summary>
        private bool NamesCopy()
        {
            return SourceTypes.Of(model).OfType<MemberType>().Any(type => MakesCopyUnasked(type) || Extended(type).Any(HoldsCopy) || Fillers(type).Any(MentionsCopy))
                || model.GenericCalls.All().Any(call => call.TypeArguments.Any(MentionsCopy));
        }

        private bool NamesCopy(object node)
        {
            return Stated(node).Any(MentionsCopy) || node switch
            {
                NewExpression or DefaultExpression when PrintsCopy(((Expression)node).Type) => true,
                TypeReferenceExpression reference => HoldsCopy(reference.ReferencedType),
                Expression expression => HoldsCopy(expression.Type),
                _ => false,
            };
        }

        private static IEnumerable<IMistType> Extended(MemberType type)
        {
            var concrete = type as ConcreteType;
            return type.BaseAbstractTypes.Where(each => !ReferenceEquals(each, concrete?.DerivedCloneConformance)).Concat(concrete?.BaseType is { } written ? [written] : []);
        }

        private static IEnumerable<IMistType> Fillers(MemberType type)
        {
            return type is AbstractType ? [] : AbstractInheritance.Reached(TypeSlots.Reached(type), interner: null)
                .SelectMany(reached => reached.Definition.TypeSlotsList).Select(slot => TypeSlots.Filler(slot, type)).OfType<IMistType>();
        }

        private bool MakesCopyUnasked(MemberType type)
        {
            return type is ConcreteType { OwesDeclarations: false } concrete && !DefaultSynthesis.NeedsSentinel(concrete) && Stored(concrete).Any(PrintsCopy);
        }

        private bool PrintsCopy(IMistType type)
        {
            return Definition(type) is { } created && IsCopied(created) && !created.MethodsList.Exists(method => method is { Name: nameof(ToString), ParametersList.Count: 0 });
        }

        private bool HoldsCopy(IMistType type)
        {
            return Parts(type).Any(type is UnionType or ITupleType or RefinedType or IQualifiedType or TypeAlias ? HoldsCopy : MentionsCopy);
        }

        private bool MentionsCopy(IMistType type)
        {
            if(mentions.TryGetValue(type, out var known))
            {
                return known;
            }

            mentions[type] = false;
            return mentions[type] = IsCopied(Definition(type)) || Parts(type).Any(MentionsCopy);
        }

        private static IEnumerable<IMistType> Parts(IMistType type)
        {
            return CastAnalyzer.Nested(type).Concat(ClosedContainment.Children(type));
        }
    }
}