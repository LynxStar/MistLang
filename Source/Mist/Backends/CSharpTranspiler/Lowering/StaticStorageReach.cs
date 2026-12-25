using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The closings of some generic types whose static storage the program can read. C# keeps one storage for two closings
/// that share a C# type, so what a closing nothing reads would have put there must not decide what the other one finds.
/// A static member is reached by naming a closing, or bare or through the type's own parameters from a body of the type:
/// a static method's or accessor's, which a named closing reached first, or any other, which any closing's instance runs.
/// </summary>
internal sealed class StaticStorageReach
{
    private readonly HashSet<IMistType> everywhere = new(ReferenceEqualityComparer.Instance);

    private readonly HashSet<string> named;

    private StaticStorageReach(ProgramModelClass model, IReadOnlyCollection<ConcreteType> declarations)
    {
        var written = new List<IMistType>();

        foreach(var root in EmittedSources.Bodies(model))
        {
            foreach(var node in BodyWalker.DescendantsAndSelf(root.Root))
            {
                if(BareStatic(node) is { } owner)
                {
                    everywhere.UnionWith(declarations.Where(declaration => UnsafeReach.DerivesFrom(declaration, owner)
                        && !(RunsForANamedClosing(root.Member) && UnsafeReach.DerivesFrom(root.Owner, owner))));
                }
                else if(node is TypeReferenceExpression { ReferencedType: var type })
                {
                    var closed = BodyEmitter.Unaliased(TypeNameEmitter.Closed(type));
                    written.AddRange(closed is TypeParameter ? [closed] : declarations
                        .Where(declaration => UnsafeReach.DerivesFrom(closed, declaration)).Select(declaration => UnsafeReach.ClosedOwner(declaration, closed)));
                }
            }
        }

        named = StampInstantiations.Closings(model, written).Select(type => type.FullyQualifiedName).ToHashSet(StringComparer.Ordinal);
    }

    public static StaticStorageReach Of(ProgramModelClass model, IReadOnlyCollection<ConcreteType> declarations)
    {
        return new StaticStorageReach(model, declarations);
    }

    public bool Reads(IMistType closing)
    {
        return named.Contains(closing.FullyQualifiedName) || (closing is ConstructedType constructed && everywhere.Contains(constructed.Definition));
    }

    private static MemberType? BareStatic(object node)
    {
        return node switch
        {
            FieldReferenceExpression { Field: { Modifiers.IsStatic: true } field } => field.DeclaringType,
            PropertyReferenceExpression { Property: { Modifiers.IsStatic: true } property } => property.DeclaringType,
            MethodReferenceExpression { Method: { Modifiers.IsStatic: true } method } => method.DeclaringType,
            FunctionReferenceExpression { Receiver: null, Method: { Modifiers.IsStatic: true } method } => method.DeclaringType,
            TypeReferenceExpression { ReferencedType: ConstructedType { Definition: MemberType definition } type }
                when type.TypeArguments.SequenceEqual(definition.TypeParametersList, ReferenceEqualityComparer.Instance) => definition,
            _ => null,
        };
    }

    private static bool RunsForANamedClosing(object? member)
    {
        return member switch
        {
            Operator or CastOperator => false,
            Method method => method is { Modifiers.IsStatic: true, SlotKind: NativeSlotKind.None },
            Property property => property.Modifiers.IsStatic,
            Field field => field.Modifiers.IsStatic,
            _ => false,
        };
    }
}