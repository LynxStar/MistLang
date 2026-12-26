using System.Collections.Immutable;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Lowering;

internal sealed record ClosedMember(ClosedSignature Signature, LoweredBody Body);

internal sealed record ClosedField(Field Declaration, IMistType Type, MethodKey? Initializer);

internal sealed record ClosedType(IMistType Type, ConcreteType Declaration, ImmutableArray<ClosedField> Fields, ImmutableArray<ClosedMember> Members);

internal sealed record ClosedProgram(
    MethodKey? Entry,
    ImmutableArray<ClosedType> Declarations,
    ImmutableArray<IMistType> Types,
    ImmutableArray<ClosedSignature> Supplied);

internal sealed class CloseDeclarations(Func<ClosedSignature, LoweredBody> lower)
{
    private readonly HashSet<IMistType> types = new(Defaultability.ClosingComparer);
    private readonly List<ClosedType> declarations = [];
    private readonly HashSet<MethodKey> methods = [];
    private readonly Queue<ClosedSignature> pending = new();
    private readonly List<ClosedSignature> supplied = [];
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

        var closure = new CloseDeclarations(signature =>
            BodyLowering.Lower(analysis.Request(signature.Key.Declaration, signature.Closing)));
        return closure.From(entry, project.CompilationUnits.SelectMany(unit => unit.Types));
    }

    public ClosedProgram From(Method? entry, IEnumerable<DeclaredType> roots)
    {
        var start = entry is null ? null : MethodKey.Plain(entry);
        if(start is not null)
        {
            Reach(start);
        }

        foreach(var root in roots)
        {
            if(root is not ConcreteType type)
            {
                throw new UnsupportedConstructException($"declaration {root.GetType().Name} {root.Name}");
            }

            if(type.TypeParametersList.Count != 0)
            {
                continue;
            }

            Reach(type);
            foreach(var property in type.PropertiesList)
            {
                Reach(MemberBody.Getter(property, type));
            }

            foreach(var method in type.ConstructorsList.Cast<Method>().Concat(type.MethodsList))
            {
                if(method.TypeParametersList.Count == 0)
                {
                    Reach(MethodKey.Plain(method));
                }
            }
        }

        while(pending.TryDequeue(out var signature))
        {
            var body = lower(signature);
            members.Add(new ClosedMember(signature, body));
            foreach(var type in body.References.Types)
            {
                Reach(type);
            }

            foreach(var called in body.References.Calls)
            {
                Reach(called);
            }
        }

        var byOwner = members.ToLookup(member => member.Signature.Key.Owner, Defaultability.ClosingComparer);
        return new ClosedProgram(start, [.. declarations.Select(type => type with { Members = [.. byOwner[type.Type]] })], [.. types], [.. supplied]);
    }

    private void Reach(MethodKey key)
    {
        if(!methods.Add(key))
        {
            return;
        }

        var method = key.Declaration;
        if(method.TypeParametersList.Count != key.Arguments.Length)
        {
            throw new UnsupportedConstructException($"open method {method.Name}");
        }

        Reach(key.Owner);
        var signature = key.Close();
        Reach(signature.Result);
        foreach(var parameter in signature.Parameters)
        {
            Reach(parameter);
        }

        if(method.IsSupplied || method.DeclaringType?.Assembly.Kind == MistAssemblyKind.Ambient)
        {
            if(key.Arguments.Length > 0)
            {
                throw new UnsupportedConstructException($"supplied generic method {method.Name}");
            }

            supplied.Add(signature);
            return;
        }

        pending.Enqueue(signature);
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

        if(type is FunctionType function)
        {
            Reach(function.ReturnType);
            foreach(var parameter in function.ParameterTypes)
            {
                Reach(parameter);
            }

            return;
        }

        if(TypeClasses.Awaited(type) is { } awaited)
        {
            Reach(awaited);
            return;
        }

        if(type is UnionType union)
        {
            foreach(var part in union.Constituents)
            {
                Reach(part);
            }

            return;
        }

        if(ProgramModel.OptionalUnion.IsVoid(type) || TypeClasses.Declaration(type) is not ConcreteType declaration
            || declaration.IsSupplied || !declaration.Assembly.HasMistSource)
        {
            return;
        }

        var obstacle = declaration switch
        {
            { TypeParametersList.Count: > 0 } when type is not ConstructedType => "open generic type",
            { BaseType: not null } => "inheritance",
            _ when declaration.BaseAbstractTypes.Any(parent => parent != declaration.DerivedCloneConformance) => "abstract conformance",
            { IsOwned: true } => "owned type",
            { IndexersList.Count: > 0 } => "indexer",
            { OperatorsList.Count: > 0 } or { CastOperatorsList.Count: > 0 } => "declared operator",
            { NestedTypes.Count: > 0 } => "nested type",
            _ => null,
        };
        if(obstacle is not null)
        {
            throw new UnsupportedConstructException($"{obstacle} on {type.Name}");
        }

        var closing = TypeSubstitution.ForReceiver(type as ConstructedType);
        var fields = declaration.FieldsList.Select(field =>
            new ClosedField(field, closing.Apply(field.Type, interner: null), MemberBody.Initializer(field, type)));
        var closed = new ClosedType(type, declaration, [.. fields], []);
        declarations.Add(closed);
        foreach(var field in closed.Fields)
        {
            Reach(field.Type);
            if(field.Initializer is { } initializer)
            {
                Reach(initializer);
            }
        }
    }
}