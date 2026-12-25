using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// Binds every refinement predicate the program declares -- a refined alias's, a dependent type
/// parameter's `where`, a parameter's `where` -- ONCE, onto the model, before any body is bound.
/// A predicate is written in one place and read from many: every assignment into the alias, every
/// index into an array, every `is` against it. Bound here it is one pattern that every reader asking
/// what the type admits shares, and the one binding that complains of a malformed predicate. For the
/// nodes an `is` carries, see <see cref="PatternBinder.PredicateOfTest"/>.
/// </summary>
internal static class PredicateBinder
{
    public static void BindAll(Model.ProgramModel programModel, BuilderContext context)
    {
        var seen = new HashSet<MistType>(ReferenceEqualityComparer.Instance);

        foreach(var type in programModel.TypesByFQN.Values.OfType<MistType>().SelectMany(AndNested))
        {
            if(!seen.Add(type))
            {
                continue;
            }

            if(type is TypeAlias { AliasedType: { } aliased } alias)
            {
                foreach(var refined in Refinements(aliased).Where(refined => refined is { Predicate: null, PredicateScope: null }))
                {
                    BindAliasPredicate(refined, alias.Scope, context);
                }
            }

            if(type is IHasTypeParameters generic)
            {
                BindTypeParameters(generic.TypeParametersList, type.Scope, context);
            }

            if(type is MemberType { OwesDeclarations: false } member)
            {
                foreach(var method in member.EnumerateDelegates())
                {
                    BindTypeParameters(method.TypeParametersList, method.Scope, context);
                    BindParameters(method.ParametersList, method.Scope, context);
                }

                foreach(var indexer in member.IndexersList)
                {
                    BindParameters(indexer.ParametersList, type.Scope, context);
                }
            }
        }

        foreach(var block in programModel.Namespaces.Values.SelectMany(ns => ns.RegisteredExtensions))
        {
            foreach(var method in block.MethodsList)
            {
                BindTypeParameters(method.TypeParametersList, method.Scope, context);
                BindParameters(method.ParametersList, method.Scope, context);
            }
        }
    }

    private static void BindAliasPredicate(RefinedType refined, Scope scope, BuilderContext context)
    {
        var diagnostics = context.Diagnostics;
        var priorCount = diagnostics.Admitted.Count;
        refined.Predicate = PatternBinder.BindRefinement(refined, Context(scope), context);
        refined.PredicateScope = scope;

        if(refined is { Predicate: null, BaseType: UnknownType }
            && !diagnostics.Admitted.Skip(priorCount).Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.InvalidUnknownRefinementPredicate, refined.PredicateNode, null,
                DiagnosticSnapshot.Type(refined, refined.Name));
        }
    }

    private static void BindTypeParameters(IEnumerable<TypeParameter> parameters, Scope scope, BuilderContext context)
    {
        foreach(var parameter in parameters)
        {
            if(parameter.RefinementNode is AndPatternNode predicate && parameter.Refinement is null)
            {
                var valueType = parameter.Domain is { } domain
                    ? OperatorAdmissibility.Underlying(domain)
                    : context.Resolver.LookupWellKnown(WellKnownTypes.Int32);
                parameter.Refinement = PatternBinder.BindPredicate(predicate, valueType, Context(scope), context);
            }
        }
    }

    public static void BindParameters(IEnumerable<Parameter> parameters, Scope scope, BuilderContext context)
    {
        var declared = parameters.ToList();

        if(declared.Select(parameter => parameter.Type).OfType<RefinedType>().FirstOrDefault(refined => refined.Predicate is null) is not { } unbound)
        {
            return;
        }

        var siblings = new BodyScope(scope);

        // The body binder reports a repeated parameter name; declaring them here must not report it again.
        foreach(var parameter in declared)
        {
            siblings.DeclareLocal(BodyBinder.ParameterLocal(parameter), (SyntaxNode?)parameter.DeclarationNode ?? unbound.PredicateNode, new DiagnosticBag());
        }

        foreach(var parameter in declared)
        {
            if(parameter.Type is RefinedType { Predicate: null } refined)
            {
                refined.Predicate = PatternBinder.BindRefinement(refined, new BindingContext(siblings, returnType: null), context);
                refined.PredicateScope = siblings;
            }
        }
    }

    private static BindingContext Context(Scope scope)
    {
        return new BindingContext(new BodyScope(scope), returnType: null);
    }

    private static IEnumerable<MistType> AndNested(MistType type)
    {
        yield return type;

        foreach(var nested in type.NestedTypes.SelectMany(AndNested))
        {
            yield return nested;
        }
    }

    private static IEnumerable<RefinedType> Refinements(IMistType type)
    {
        return type switch
        {
            RefinedType refined => [refined],
            UnionType union => union.Constituents.OfType<RefinedType>(),
            _ => [],
        };
    }
}