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
internal sealed class TypeParameterDomainResolver : IParameterDomains
{
    private readonly BuilderContext context;
    private readonly ScopeResolver resolver;
    private readonly ParameterDomains domains;
    public bool IsSettled => domains.IsSettled;

    public TypeParameterDomainResolver(BuilderContext context, ScopeResolver resolver, bool isSettled = false)
    {
        this.context = context;
        this.resolver = resolver;
        domains = new ParameterDomains(this, isSettled);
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
        domains.Resolve(typeParameter, location);
    }

    public void Settle()
    {
        domains.Settle();
    }

    bool IParameterDomains.IsPack(ITypeParameter parameter)
    {
        return ((TypeParameter)parameter).IsPack;
    }

    bool IParameterDomains.IsDependent(ITypeParameter parameter)
    {
        return ((TypeParameter)parameter).IsDependent;
    }

    int? IParameterDomains.PackLength(ITypeParameter parameter)
    {
        return ((TypeParameter)parameter).PackLength;
    }

    bool IParameterDomains.HasPrimitive(ITypeParameter parameter)
    {
        return ((TypeParameter)parameter).DomainPrimitive is not null;
    }

    string? IParameterDomains.DomainName(ITypeParameter parameter)
    {
        return ((TypeParameter)parameter).DomainTypeName;
    }

    IMistType IParameterDomains.StandardType()
    {
        return resolver.LookupWellKnown(WellKnownTypes.Type);
    }

    IMistType IParameterDomains.ArrayOf(IMistType element, int? length)
    {
        return resolver.ConstructArray(element, length);
    }

    IMistType IParameterDomains.Primitive(ITypeParameter parameter)
    {
        return resolver.LookupWellKnown(((TypeParameter)parameter).DomainPrimitive!);
    }

    TypeResolution IParameterDomains.Lookup(ITypeParameter parameter, string name)
    {
        var result = ((TypeParameter)parameter).Scope.Lookup(new LookupRequest(name, MemberVisibility.None, null));
        return new TypeResolution((result as TypeResult)?.Type ?? ErrorType.Instance);
    }

    TypeResolution IParameterDomains.ResolveNamed(ITypeParameter parameter, string name, SyntaxNode annotation)
    {
        return resolver.ResolveNamedTypeWithFailure(name, ((TypeParameter)parameter).Scope, annotation);
    }

    bool IParameterDomains.IsError(IMistType domain)
    {
        return domain is ErrorType;
    }

    void IParameterDomains.RecordFailure(ITypeParameter parameter, bool failed)
    {
        ((TypeParameter)parameter).DomainResolutionFailed = failed;
    }

    void IParameterDomains.Expand(ITypeAlias alias)
    {
        _ = resolver.ExpandAlias((TypeAlias)alias, typeArgs: null);
    }

    void IParameterDomains.Assign(ITypeParameter parameter, IMistType domain)
    {
        ((TypeParameter)parameter).Domain = (MistType)domain;
    }

    bool IParameterDomains.IsPrimitive(IMistType domain)
    {
        return WellKnownTypes.PrimitiveTypes.Any(primitive => primitive.FullyQualifiedName == domain.FullyQualifiedName);
    }

    bool IParameterDomains.IsAdmitted(IMistType domain)
    {
        return DependentDomains.Primitive(domain) is not null;
    }

    void IParameterDomains.Reject(IMistType domain, SyntaxNode annotation)
    {
        context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.DisallowedDependentDomain, annotation, null, DiagnosticSnapshot.Type(domain));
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
}