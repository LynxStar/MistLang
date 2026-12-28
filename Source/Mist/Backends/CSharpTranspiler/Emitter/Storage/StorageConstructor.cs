using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Storage;

internal sealed record BaseConversion(CsType Destination, ImmutableArray<string> Fields, StorageConstructor? Constructor);

internal sealed record StorageConstructor(CsSignature Signature, ImmutableArray<string> Fields, StorageConstructor? Base)
{
    public int Tags => Signature.Parameters.Length - Fields.Length;

    public static (ILookup<IMistType, StorageConstructor> Constructors, ILookup<IMistType, BaseConversion> Conversions) Choose(
        ClosedProgram program, IReadOnlyDictionary<MethodKey, CsSignature> signatures,
        Func<IMistType, CsType> represent)
    {
        var declarations = program.Declarations.ToDictionary(type => type.Type, ClosingComparison.Copy);
        var selected = new List<(IMistType Owner, StorageConstructor Shape)>();
        StorageConstructor include(ClosedType type, ImmutableArray<string> fields)
        {
            var prior = selected.Where(item => ClosingComparison.Copy.Equals(item.Owner, type.Type)).Select(item => item.Shape);
            if(prior.FirstOrDefault(shape => shape.Fields.SequenceEqual(fields)) is { } match)
            {
                return match;
            }

            var own = type.Fields.ToDictionary(field => field.Declaration.Name);
            var parent = type.Declaration is ClassType && type.Table.Base is { } table
                ? include(declarations[table.Owner], [.. fields.Where(name => !own.ContainsKey(name))]) : null;
            var parameters = fields.Select(name => own.TryGetValue(name, out var field)
                ? Representation.Stored(represent(field.Type)) : parent!.Parameter(name));
            var arities = type.Members.Where(member => member.Signature.Key.Declaration is Constructor)
                .Select(member => signatures[member.Signature.Key].Parameters.Length).Concat(prior.Select(shape => shape.Signature.Parameters.Length));
            var shape = Create((CsNamed)represent(type.Type), fields, parameters, arities, parent);
            selected.Add((type.Type, shape));
            return shape;
        }

        foreach(var use in program.Declarations.SelectMany(type => type.Members).SelectMany(member => Allocations(member.Body.Block)))
        {
            _ = include(declarations[use.Type], [.. use.StorageFields!]);
        }

        var conversions = new List<(IMistType Owner, BaseConversion Shape)>();
        foreach(var type in program.Declarations.Where(item => item.Declaration is StructType))
        {
            for(var ancestor = type.Table.Base; ancestor is not null; ancestor = ancestor.Base)
            {
                var fields = ancestor.Fields.Where(InheritedMembers.Inherited).Select(field => field.Declaration.Name).ToImmutableArray();
                var constructor = ancestor.WholeValue is null ? include(declarations[ancestor.Owner], fields) : null;
                conversions.Add((type.Type, new BaseConversion(represent(ancestor.Owner), fields, constructor)));
            }
        }

        return (selected.ToLookup(item => item.Owner, item => item.Shape, ClosingComparison.Copy),
            conversions.ToLookup(item => item.Owner, item => item.Shape, ClosingComparison.Copy));
    }

    private CsType Parameter(string name)
    {
        return Signature.Parameters[Tags + Fields.IndexOf(name)];
    }

    public static StorageConstructor Create(CsNamed owner, ImmutableArray<string> fields, IEnumerable<CsType> parameters,
        IEnumerable<int> arities, StorageConstructor? parent = null)
    {
        var used = arities.ToHashSet();
        var tags = 1;
        while(used.Contains(fields.Length + tags))
        {
            tags++;
        }

        var signature = new CsSignature(owner, owner.Name, null, false,
            [.. Enumerable.Repeat(new CsNamed("System", "ValueTuple"), tags), .. parameters]);
        return new StorageConstructor(signature, fields, parent);
    }

    private static IEnumerable<Construct> Allocations(LoweredBlock block)
    {
        foreach(var operation in StepWalk.Statements(block).Select(StepWalk.OperationOf))
        {
            if(operation is Construct { StorageFields: not null } creation)
            {
                yield return creation;
            }

            if(StepWalk.FunctionOf(operation) is { } function)
            {
                foreach(var nested in Allocations(function.Block))
                {
                    yield return nested;
                }
            }
        }
    }
}