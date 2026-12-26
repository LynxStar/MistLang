using System.Collections.Immutable;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Lowering;

internal sealed record ClosedMember(Method Declaration, LoweredBody Body);

internal sealed record ClosedType(ConcreteType Declaration, ImmutableArray<Field> Fields, ImmutableArray<ClosedMember> Members);

internal sealed record ClosedProgram(
    Method? Entry,
    ImmutableArray<ClosedType> Declarations,
    ImmutableArray<IMistType> Types,
    ImmutableArray<Method> Supplied);

internal sealed class CloseDeclarations(Func<Method, LoweredBody> lower)
{
    private readonly HashSet<IMistType> types = [];
    private readonly HashSet<ConcreteType> declarations = [];
    private readonly HashSet<Field> fields = [];
    private readonly HashSet<Method> methods = [];
    private readonly Queue<Method> pending = new();
    private readonly List<Method> supplied = [];
    private readonly List<ClosedMember> members = [];

    public static ClosedProgram Build(MistAssembly project, AnalysisHandoff analysis)
    {
        var entry = EntryPointSelection.Of(project) switch
        {
            EntryPointSelection.Main main => project.EntryPoints.Single(method => method.DeclaringType?.FullyQualifiedName == main.Class),
            EntryPointSelection.None => null,
            _ => throw new UnsupportedConstructException("top-level statements or an unresolved entry point"),
        };

        if(project.CompilationUnits.Any(unit => unit.Extensions.Count > 0))
        {
            throw new UnsupportedConstructException("extension blocks");
        }

        var closure = new CloseDeclarations(method => BodyLowering.Lower(analysis.Request(method, TypeSubstitution.Empty)));
        return closure.From(entry, project.CompilationUnits.SelectMany(unit => unit.Types));
    }

    public ClosedProgram From(Method? entry, IEnumerable<DeclaredType> roots)
    {
        if(entry is not null)
        {
            Reach(entry);
        }

        foreach(var root in roots)
        {
            Reach(root);
            if(root is not ConcreteType type)
            {
                throw new UnsupportedConstructException($"declaration {root.GetType().Name} {root.Name}");
            }

            foreach(var field in type.FieldsList)
            {
                Reach(field);
            }

            foreach(var method in type.ConstructorsList.Cast<Method>().Concat(type.MethodsList))
            {
                Reach(method);
            }
        }

        while(pending.TryDequeue(out var method))
        {
            var body = lower(method);
            members.Add(new ClosedMember(method, body));
            foreach(var type in body.References.Types)
            {
                Reach(type);
            }

            foreach(var field in body.References.Fields)
            {
                Reach(field);
            }

            foreach(var called in body.References.Calls)
            {
                Reach(called);
            }
        }

        var closed = declarations.Select(type => new ClosedType(type,
            [.. type.FieldsList.Where(fields.Contains)], [.. members.Where(member => member.Declaration.DeclaringType == type)]));
        return new ClosedProgram(entry, [.. closed], [.. types], [.. supplied]);
    }

    private void Reach(Method method)
    {
        if(!methods.Add(method))
        {
            return;
        }

        Reach(method.DeclaringType ?? throw new UnsupportedConstructException($"local function {method.Name}"));
        if(method.TypeParametersList.Count > 0)
        {
            throw new UnsupportedConstructException($"generic method {method.Name}");
        }

        if(method.IsSupplied || method.DeclaringType.Assembly.Kind == MistAssemblyKind.Ambient)
        {
            supplied.Add(method);
            return;
        }

        pending.Enqueue(method);
    }

    private void Reach(Field field)
    {
        if(field.Initializer is not null)
        {
            throw new UnsupportedConstructException($"field initializer {field.Name}");
        }

        _ = fields.Add(field);
        Reach(field.DeclaringType!);
        Reach(field.Type);
    }

    private void Reach(IMistType type)
    {
        if(!types.Add(type))
        {
            return;
        }

        var underlying = TypeClasses.Unaliased(type);
        if(!ReferenceEquals(underlying, type))
        {
            Reach(underlying);
            return;
        }

        if(TypeClasses.ArrayElement(type) is { } element)
        {
            Reach(element);
            return;
        }

        if(ProgramModel.OptionalUnion.IsVoid(type) || type is not ConcreteType declaration || declaration.IsSupplied || !declaration.Assembly.HasMistSource)
        {
            return;
        }

        var obstacle = declaration switch
        {
            { TypeParametersList.Count: > 0 } => "generic type",
            { BaseType: not null } => "inheritance",
            _ when declaration.BaseAbstractTypes.Any(parent => parent != declaration.DerivedCloneConformance) => "abstract conformance",
            { IsOwned: true } => "owned type",
            { PropertiesList.Count: > 0 } => "property",
            { IndexersList.Count: > 0 } => "indexer",
            { OperatorsList.Count: > 0 } or { CastOperatorsList.Count: > 0 } => "declared operator",
            { NestedTypes.Count: > 0 } => "nested type",
            _ => null,
        };
        if(obstacle is not null)
        {
            throw new UnsupportedConstructException($"{obstacle} on {type.Name}");
        }

        _ = declarations.Add(declaration);
    }
}