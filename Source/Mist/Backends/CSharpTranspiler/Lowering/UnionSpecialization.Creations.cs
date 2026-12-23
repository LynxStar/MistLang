using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    /// <summary>
    /// The slots <see cref="SlotRoutes"/> has to route before a copy can name what its body names. A body creates a type over
    /// its own parameter, and only the copy whose argument holds <c>unknown</c> closes it to a type the carrier route spells
    /// <c>dynamic</c>.
    /// </summary>
    public static IReadOnlyList<TypeParameter> UnspelledInCopies(IEnumerable<SourceRoot> bodies)
    {
        return active is { } plan && (plan.types.Count > 0 || plan.methods.Count > 0)
            ? [.. bodies.SelectMany(plan.UnspelledInCopies).Distinct()]
            : [];
    }

    private IEnumerable<TypeParameter> UnspelledInCopies(SourceRoot root)
    {
        var copies = Copies(root.Owner as MemberType, root.Member as Method).ToList();
        if(copies.Count == 0)
        {
            return [];
        }

        return BodyWalker.DescendantsAndSelf(root.Root)
            .Select(NamedByCopy)
            .OfType<IMistType>()
            .Where(named => TypeParameterReach.Carried(named).Count > 0)
            .SelectMany(named => copies.SelectMany(copy => SlotRoutes.Holding(copy.Apply(named, interner: null))))
            .Where(slot => !SlotRoutes.IsValueRouted(slot));
    }

    private IEnumerable<TypeSubstitution> Copies(MemberType? owner, Method? method)
    {
        var instances = owner is not null && types.TryGetValue(owner, out var closings)
            ? closings.ConvertAll(TypeSubstitution.ForReceiver)
            : [];

        if(method is null || !methods.TryGetValue(method, out var calls))
        {
            return instances;
        }

        var closed = calls.ConvertAll(arguments => TypeSubstitution.ForMethod(method, arguments));
        return instances.Count == 0 ? closed : instances.SelectMany(instance => closed.Select(instance.Extend));
    }

    private static IMistType? NamedByCopy(object node)
    {
        return node switch
        {
            NewExpression creation => creation.Type,
            TypeLiteralExpression literal => literal.ReferencedType,
            TypeReferenceExpression reference => reference.ReferencedType,
            _ => null,
        };
    }
}