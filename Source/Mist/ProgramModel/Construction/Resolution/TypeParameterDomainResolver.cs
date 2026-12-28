using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Resolution;

/// <summary>
/// Fills in <see cref="TypeParameter.Domain"/> -- the type whose values fill the slot, which is
/// <c>Standard.Type</c> for an ordinary parameter and the annotated value type for a dependent one.
/// <para>
/// A separate pass because a parameter is CREATED before Standard is registered and cannot resolve
/// anything then, while every later consumer wants to ask which domain rather than merely whether
/// there is one. What crosses that gap is a well-known descriptor or a name, never the annotation's
/// syntax; see <see cref="TypeParameter.DomainPrimitive"/>.
/// </para>
/// </summary>
internal sealed class TypeParameterDomainResolver
{
    private readonly BuilderContext context;
    private readonly ScopeResolver resolver;
    private readonly List<(IMistType Domain, SyntaxNode Annotation)> unsettled = [];
    public bool IsSettled { get; private set; }

    public TypeParameterDomainResolver(BuilderContext context, ScopeResolver resolver, bool isSettled = false)
    {
        this.context = context;
        this.resolver = resolver;
        IsSettled = isSettled;
    }

    /// <param name="location">
    /// Where a rejected domain is reported. Passed in rather than kept on the parameter, so a
    /// declaration's syntax reaches the diagnostic without reaching the model.
    /// </param>
    public void Resolve(IReadOnlyList<TypeParameter> typeParameters, SyntaxNode? location)
    {
        foreach(var typeParameter in typeParameters)
        {
            Resolve(typeParameter, location);
        }
    }

    public void Resolve(TypeParameter typeParameter, SyntaxNode? location)
    {
        var annotation = Annotation(typeParameter.Ordinal, location);

        if(ResolveDomain(typeParameter, annotation) is not MistType domain)
        {
            return;
        }

        typeParameter.Domain = domain;

        // A pack is exempt because its domain is Type[] by construction rather than by
        // annotation, and what carries its identity is the element types it holds.
        if(annotation is null || !typeParameter.IsDependent || typeParameter.PackKind != TypePackKind.None)
        {
            return;
        }

        if(Underlying(domain) is not StructType structType
            || WellKnownTypes.PrimitiveTypes.Any(primitive => primitive.FullyQualifiedName == structType.FullyQualifiedName))
        {
            _ = Admits(domain, annotation);
        }
        else if(!IsSettled || Admits(domain, annotation))
        {
            unsettled.Add((domain, annotation));
        }
    }

    /// <summary>
    /// Judges the domains whose answer needed a struct's modifiers and fields, which exist only once every
    /// type's members are built (runtime-dependent-values Requirement 6). Every domain resolved after this is
    /// judged where it is resolved. A struct admitted here is judged once more when the predicates of the ranges
    /// among its fields and the values of enum members are bound, since only then is it known whether each holds its default.
    /// </summary>
    public void Settle()
    {
        IsSettled = true;

        _ = unsettled.RemoveAll(entry => !Admits(entry.Domain, entry.Annotation));
    }

    private bool Admits(IMistType domain, SyntaxNode annotation)
    {
        if(DependentDomains.Primitive(domain) is not null)
        {
            return true;
        }

        context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.DisallowedDependentDomain, annotation, null, DiagnosticSnapshot.Type(domain));

        return false;
    }

    /// <summary>
    /// The public static get-only property each dependent parameter of a type projects its value
    /// through, read by qualification. Kept on the parameter rather than in the type's property list,
    /// which every rule and emitter walks as members the program wrote; an intrinsic type is skipped
    /// because its target already answers the parameter's name, as an array's Length does.
    /// </summary>
    public static void ProjectValues(MemberType type)
    {
        if(type.Modifiers.IsIntrinsic
            || (type.DeclarationNode is BodyTypeTypeDeclarationNode { TypeBody.Modifiers: var modifiers } && modifiers.Any(modifier => modifier is IntrinsicModifierModifierNode)))
        {
            return;
        }

        Project(type.TypeParametersList, type);
    }

    /// <summary>
    /// An alias's projection has no declaring type: the alias emits nothing, so its read is the value
    /// the use supplies (dependent-types Requirement 7.5), whether or not its target names that position.
    /// </summary>
    public static void ProjectValues(TypeAlias alias)
    {
        Project(alias.TypeParametersList, declaring: null);
    }

    private static void Project(IEnumerable<TypeParameter> parameters, MemberType? declaring)
    {
        foreach(var parameter in parameters)
        {
            if(parameter is { IsDependent: true, IsPack: false, Domain: { } domain })
            {
                parameter.ValueProperty = new Property(
                    parameter.Name, domain, new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true, IsReadonly = true, IsPure = true })
                {
                    DeclaringType = declaring,
                    Getter = new PropertyAccessor(),
                    ProjectedParameter = parameter,
                };
            }
        }
    }

    /// <summary>
    /// Read through as <see cref="DependentDomains"/> reads a domain. An alias is the spelling the
    /// standard library uses: <c>Array</c>'s length is declared against one, not against the
    /// refinement it names.
    /// </summary>
    private static IMistType Underlying(IMistType domain)
    {
        return domain switch
        {
            RefinedType refined => Underlying(refined.BaseType),
            TypeAlias { AliasedType: { } aliased } => Underlying(aliased),
            _ => domain,
        };
    }

    private static SyntaxNode? Annotation(int ordinal, SyntaxNode? location)
    {
        var parameters = location switch
        {
            TypeParameterListNode list => list,
            BodyTypeTypeDeclarationNode body => body.TypeBody.TypeParams,
            TypeBodyDeclarationNode body => body.TypeParams,
            TypeAliasDeclarationNode alias => alias.TypeParams,
            NewtypeDeclarationNode newtype => newtype.TypeParams,
            _ => null,
        };

        if(parameters is null || ordinal > parameters.TypeParameters.Length)
        {
            return location;
        }

        var parameter = ordinal == 0 ? parameters.TypeParameter : parameters.TypeParameters[ordinal - 1];

        return parameter switch
        {
            NamedConstraintDependentTypeParameterTypeParameterNode named => named.ConstraintName,
            DependentTypeParameterTypeParameterNode dependent => dependent.ValueType,
            _ => parameter,
        };
    }

    private IMistType? ResolveDomain(TypeParameter typeParameter, SyntaxNode? location)
    {
        // A pack ranges over Type[], which is the whole of why `params TArgs` is the dependent
        // parameter `Type[]:TArgs` rather than a kind of its own. A fixed-size domain pins the
        // arity here, the same way a sized array's length does.
        if(typeParameter.PackKind != TypePackKind.None)
        {
            return NotError(
                resolver.ConstructArray(
                    resolver.LookupWellKnown(WellKnownTypes.Type), typeParameter.PackLength));
        }

        if(typeParameter.DomainPrimitive is { } primitive)
        {
            return NotError(resolver.LookupWellKnown(primitive));
        }

        if(typeParameter.DomainTypeName is { } name)
        {
            var resolution = location is null
                ? new TypeResolution((typeParameter.Scope.Lookup(new LookupRequest(name, MemberVisibility.None, null)) as TypeResult)?.Type ?? ErrorType.Instance)
                : resolver.ResolveNamedTypeWithFailure(name, typeParameter.Scope, location);
            typeParameter.DomainResolutionFailed = resolution is { Type: ErrorType, IsFailed: true };
            var named = resolution.Type;

            if(named is TypeAlias { AliasedType: null } alias)
            {
                _ = resolver.ExpandAlias(alias, typeArgs: null);
            }

            return NotError(named);
        }

        return NotError(resolver.LookupWellKnown(WellKnownTypes.Type));
    }

    /// <summary>
    /// Leaves an unresolvable domain UNSET rather than recording <see cref="ErrorType"/>, so that
    /// "this domain could not be resolved" stays the same answer a consumer already handles today
    /// and no caller gains an error type it was not written to expect.
    /// </summary>
    private static IMistType? NotError(IMistType? type)
    {
        return type is ErrorType ? null : type;
    }
}