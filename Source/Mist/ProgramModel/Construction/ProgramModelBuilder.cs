using Mist.Common.Diagnostics;
using Mist.Driver.Contracts;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Scaffolding;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction;

public sealed class ProgramModelBuilder
{
    public static IProgramModel? Build(
        MistCompilation compilation,
        CompilerOptions options,
        DiagnosticBag diagnostics,
        IAmbientTypeProvider ambientProvider)
    {
        diagnostics.Stage = PipelineStage.SemanticModelConstruction;
        var programModel = new Model.ProgramModel();

        RegisterAssemblies(programModel, compilation, options, diagnostics);

        var context = new BuilderContext(programModel, diagnostics, ambientProvider);
        var unitBuilder = new CompilationUnitBuilder(context);

        // Phase 1.
        foreach(var unit in compilation.Units)
        {
            _ = unitBuilder.Build(unit);
        }

        // Phase 1b: after the units, so the Standard Library shells exist for the provider to resolve
        // well-known type aliases against.
        ambientProvider.BuildAndRegister(programModel);

        UsingValidation.Run(context);

        // Phase 1c: newtypes over Mist classes and structs become their renamed clones.
        NewtypeCloner.CloneAll(context);

        // Phase 2a: Resolve member signatures on all registered types.
        var sourceTypes = programModel
            .TypesByFQN
            .Values
            .Where(t => t.Assembly.HasMistSource)
            .ToList()
            ;

        var clones = sourceTypes.OfType<ConcreteType>().Where(concrete => concrete.CloneSource is not null).ToList();
        var bindAttributes = BuildMemberSignatures(sourceTypes, clones, context);

        // Binding a body or an attribute argument walks base chains and needs them to end. ProgramAnalysisRunner reports the cycle and reads no body.
        if(InheritanceCycleAnalyzer.Decide(SourceTypes.Of(programModel)).Count > 0)
        {
            return programModel;
        }

        bindAttributes();
        context.Domains.Settle();

        foreach(var clone in clones)
        {
            NewtypeConversions.Synthesize(clone, context.ProgramModel.TypeInterner);
        }

        // Phase 2b: Resolve extension blocks (after all types are fully resolved).
        var extensionBuilder = new ExtensionBuilder(context, context.Resolver);
        extensionBuilder.BuildAll();

        // Phase 2c.
        var conformanceBuilder = new ConformanceBuilder(context, context.Resolver);
        conformanceBuilder.BuildAll();

        // Phase 2d: after conformances, which a field's clonability reads, and before bodies, which call the result.
        CloneSynthesis.Run(sourceTypes, programModel);
        DropSynthesis.Run(sourceTypes);

        foreach(var clone in clones)
        {
            NewtypeConversions.SynthesizeDerived(clone, context.ProgramModel.TypeInterner);
        }

        // Phase 3.
        PredicateBinder.BindAll(programModel, context);
        MemberBinder.BindEnums(sourceTypes, context);
        context.Domains.Settle();
        MemberBinder.BindAll(sourceTypes.Where(type => type is not ConcreteType { CloneSource: not null }), context);
        CloneDiagnostics.Run(clones, clone => MemberBinder.BindAll([clone], context), diagnostics);

        foreach(var clone in clones)
        {
            NewtypeConversions.Bind(clone, context);
        }

        MemberBinder.BindExtensions(
            programModel.Namespaces.Values.SelectMany(ns => ns.RegisteredExtensions),
            context);
        context.TupleReads.Settle(context);

        return programModel;
    }

    private static void ResolveAliasesAndDomains(IReadOnlyList<IMistType> sourceTypes, BuilderContext context)
    {
        var typeAliasBuilder = new TypeAliasBuilder(context, context.Resolver);

        // Aliases resolve ahead of every other kind because alias expansion happens at
        // resolution (ScopeResolver.ExpandAlias): a member signature naming Optional<int>
        // needs the alias's target already in place when the signature is resolved.
        context.Resolver.AliasTarget = alias =>
        {
            typeAliasBuilder.Build(alias);
            return alias.AliasedType;
        };

        var parameterizedTypes = sourceTypes.OfType<IHasTypeParameters>().ToList();
        var pendingDomains = parameterizedTypes.SelectMany(type => type.TypeParametersList).Where(parameter => parameter.Domain is null).ToHashSet();

        void completeDomain(TypeParameter parameter)
        {
            // Remove the slot first because resolving its domain can reach an alias that needs the same slot.
            if(pendingDomains.Remove(parameter))
            {
                context.Domains.Resolve(parameter, DeclarationOf(parameter.DeclaringType));
            }
        }

        context.Resolver.DomainCompleter = completeDomain;
        context.Resolver.ResolveBase = new NewtypeSourceDeclarations(context).ResolveBase;

        foreach(var typeDef in sourceTypes)
        {
            if(typeDef is TypeAlias typeAliasDef)
            {
                typeAliasBuilder.Build(typeAliasDef);
            }
        }

        foreach(var typeDef in parameterizedTypes)
        {
            foreach(var parameter in typeDef.TypeParametersList)
            {
                completeDomain(parameter);
            }

            if(typeDef is MemberType memberType)
            {
                TypeParameterDomainResolver.ProjectValues(memberType);
            }
            else if(typeDef is TypeAlias alias)
            {
                TypeParameterDomainResolver.ProjectValues(alias);
            }
        }

        context.Resolver.DomainCompleter = null;
    }

    internal static Action BuildMemberSignatures(
        IReadOnlyList<IMistType> sourceTypes, IReadOnlyList<ConcreteType> clones, BuilderContext context)
    {
        var concreteTypeBuilder = new ConcreteTypeBuilder(context, context.Resolver);
        var abstractTypeBuilder = new AbstractTypeBuilder(context, context.Resolver);
        var enumTypeBuilder = new EnumTypeBuilder(context, context.Resolver);
        var newtypeBuilder = new NewtypeBuilder(context, context.Resolver);

        var pending = sourceTypes.OfType<ConcreteType>().Where(concrete => concrete.DeclarationNode is not null && concrete.CloneSource is null).ToHashSet();
        foreach(var concrete in pending)
        {
            concreteTypeBuilder.SetModifiers(concrete);
        }

        void complete(ConcreteType concrete)
        {
            if(pending.Remove(concrete))
            {
                concreteTypeBuilder.BuildWithModifiers(concrete);
            }
        }

        // Attribute suffix lookup needs the base chains of all candidate classes, including forward declarations.
        context.Resolver.AbstractCompleter = abstractTypeBuilder.Prepare;
        var bindAttributes = context.Attributes.Defer(() =>
        {
            context.Resolver.CompleteProjectionStorage = complete;
            ResolveAliasesAndDomains(sourceTypes, context);
            NewtypeCloner.BindSources(clones, context);
            TupleNewtypes.Bind(sourceTypes.OfType<TupleNewtype>(), context);

            foreach(var typeDef in sourceTypes)
            {
                switch(typeDef)
                {
                    case ConcreteType { CloneSource: not null }:
                        break;
                    case ConcreteType concrete when concrete.DeclarationNode is not null:
                        complete(concrete);
                        break;
                    case AbstractType abstractDef:
                        abstractTypeBuilder.Build(abstractDef);
                        break;
                    case EnumType enumDef:
                        enumTypeBuilder.Build(enumDef);
                        break;
                    case Newtype newtypeDef:
                        newtypeBuilder.Build(newtypeDef);
                        break;
                }
            }
        });
        context.Resolver.CompleteProjectionStorage = null;
        context.Resolver.AbstractCompleter = null;

        newtypeBuilder.RejectCycles(sourceTypes.OfType<Newtype>());

        var cloneAttributes = new Dictionary<ConcreteType, Action>();
        CloneDiagnostics.Run(clones,
            clone => cloneAttributes.Add(clone, context.Attributes.Defer(() => concreteTypeBuilder.Build(clone))),
            context.Diagnostics);

        context.Resolver.ResolveBase = null;

        return () =>
        {
            bindAttributes();
            CloneDiagnostics.Run(clones, clone => cloneAttributes[clone](), context.Diagnostics);
        };
    }

    internal static void RegisterAssemblies(
        Model.ProgramModel programModel,
        MistCompilation compilation,
        CompilerOptions options,
        DiagnosticBag diagnostics)
    {
        // Phase 0: Establish the compilation's declaration boundaries before any type is
        // registered, and before the context that builds scopes over them. Referenced projects are
        // read straight off the compilation, so each appears exactly once by construction rather
        // than by deduplicating a scan over the units it contributed.
        //
        // Implicit usings are supplied here and nowhere else. They belong to a project, so an
        // assembly is the only thing that can hold them without one project's choice reaching
        // another's files. The standard library declares none and has no mechanism to.
        _ = programModel.AddSelfAssembly(
            options.ProjectName,
            compilation.GlobalUsings,
            compilation.EntryPoint,
            compilation.OutputType == ProjectOutputType.Library,
            string.IsNullOrEmpty(options.ProjectFolder) ? null : Path.Combine(options.ProjectFolder, "mist.toml"));

        if(compilation.HasStandardLibrary)
        {
            _ = programModel.AddStandardAssembly();
        }

        foreach(var project in compilation.Projects)
        {
            _ = programModel.AddReferenceAssembly(
                project.Name,
                project.CanonicalTomlPath,
                project.GlobalUsings,
                project.EntryPoint,
                project.OutputType == ProjectOutputType.Library,
                project.AssemblyName);
        }

        ValidateUniqueAssemblyNames(programModel.Assemblies, diagnostics);
    }

    /// <summary>
    /// Reports an error if two source-bearing assemblies share a name. Checked here rather than
    /// in a backend because it is a property of the program, not of any target: an assembly name
    /// is the handle a Mist program has on an assembly, so a duplicate is ambiguous however the
    /// program is later emitted.
    /// </summary>
    internal static void ValidateUniqueAssemblyNames(IReadOnlyList<MistAssembly> assemblies, DiagnosticBag diagnostics)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach(var assembly in assemblies)
        {
            if(!assembly.HasMistSource)
            {
                continue;
            }

            if(!seen.Add(assembly.AssemblyName))
            {
                diagnostics.ReportTyped(
                    ProgramModelDiagnostics.DuplicateAssemblyName,
                    assembly.ProjectPath is { } path ? new ProjectLocation(path, null) : new Absent(AbsenceReason.Unavailable),
                    new NameValue(assembly.AssemblyName));
            }
        }
    }

    private static Storm.Runtime.SyntaxNode? DeclarationOf(MistType? type)
    {
        return type switch
        {
            ConcreteType { NewtypeDeclaration: { } newtypeDeclaration } => newtypeDeclaration,
            MemberType member => member.DeclarationNode,
            TypeAlias alias => alias.DeclarationNode,
            Newtype newtype => newtype.DeclarationNode,
            _ => null,
        };
    }
}