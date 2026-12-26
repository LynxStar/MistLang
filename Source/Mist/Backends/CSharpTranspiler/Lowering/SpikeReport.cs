using System.Diagnostics;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed class SpikeReport(string path) : IDisposable
{
    [ThreadStatic]
    private static SpikeReport? current;

    private readonly Stopwatch timer = Stopwatch.StartNew();
    private readonly List<string> rows = [];
    private readonly HashSet<string> stamped = new(StringComparer.Ordinal);

    public static SpikeReport? Start()
    {
        current = Environment.GetEnvironmentVariable("MIST_SPIKE_REPORT") is { Length: > 0 } file ? new SpikeReport(file) : null;
        return current;
    }

    public void Dispose()
    {
        current = null;
        rows.Add($"StampInstantiations\t{stamped.Count}");
        File.WriteAllLines(path, rows);
    }

    public void Split(string stage)
    {
        rows.Add($"{stage}\t{timer.Elapsed.TotalMilliseconds:F2}");
        timer.Restart();
    }

    public static void Count(string mechanism, int count)
    {
        current?.rows.Add($"{mechanism}\t{count}");
    }

    public static void Stamp(IMistType instance)
    {
        _ = current?.stamped.Add(instance.FullyQualifiedName);
    }

    public static void Inspect(CSharpCompilation compilation, EmitResult result)
    {
        if(current is not { } report)
        {
            return;
        }

        report.timer.Stop();
        foreach(var diagnostic in result.Diagnostics.Where(diagnostic => diagnostic.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error))
        {
            report.rows.Add($"error\t{diagnostic}");
        }

        foreach(var tree in compilation.SyntaxTrees)
        {
            foreach(var node in tree.GetRoot().DescendantNodes())
            {
                var mechanism = node switch
                {
                    ParameterSyntax parameter => parameter.Identifier.ValueText switch
                    {
                        var name when name.StartsWith("__closing_", StringComparison.Ordinal) => "ClosingWitnesses",
                        var name when name.StartsWith("__construct_", StringComparison.Ordinal) => "ConstructorWitnesses",
                        var name when name.StartsWith("__default_", StringComparison.Ordinal) => "DefaultWitnesses",
                        var name when name.StartsWith("__context_", StringComparison.Ordinal) => "ContextKeyWitnesses",
                        _ => null,
                    },
                    MemberAccessExpressionSyntax { Expression: GenericNameSyntax generic, Name.Identifier.ValueText: "Supplied" or "Of" }
                        when generic.Identifier.ValueText is "MistFactory" or "MistDefaultFactory" or "MistStaticFactory" or "MistStaticDefaultFactory" => "ZeroedFactories",
                    FieldDeclarationSyntax field when field.Declaration.Type.ToString().Contains("MistHeldFactory<", StringComparison.Ordinal) => "HeldFactories",
                    InvocationExpressionSyntax call when call.Expression.ToString().StartsWith("MistStamp.", StringComparison.Ordinal) => "StorageStamping",
                    InvocationExpressionSyntax call when call.Expression.ToString().StartsWith("MistUnion.Held", StringComparison.Ordinal) => "HeldUnions",
                    _ => null,
                };
                if(mechanism is not null)
                {
                    report.rows.Add($"site\t{mechanism}\t{Path.GetFileName(Path.GetDirectoryName(tree.FilePath))}/{Path.GetFileName(tree.FilePath)}\t{node.GetLocation().GetLineSpan().StartLinePosition.Line + 1}");
                }
            }
        }

        report.timer.Start();
    }

    public static void Plan(ProgramModelClass model, IReadOnlyList<(MistType Definition, IReadOnlyList<int> Widths)> widths, VariadicUseRegistry uses)
    {
        if(current is not { } report)
        {
            return;
        }

        report.timer.Stop();
        var constructions = model.TypeInterner.ConstructedTypes.ToLookup(type => type.Definition);
        var calls = UnionSpecialization.ReportCalls(model);
        Count("MonomorphSet", widths.Count + uses.All().Count());
        Count("MonomorphSetRemaining", widths.Count(entry => !UnionSpecialization.Specializes(entry.Definition))
            + uses.All().Count(entry => !UnionSpecialization.Specializes(entry.Method)));
        foreach(var type in EmittedSources.Types(model).OfType<MemberType>().Where(TypeEmitter.ProducesDeclaration))
        {
            if(type.TypeParametersList.Count > 0)
            {
                var copies = UnionSpecialization.InstancesOf(type);
                var seen = constructions[type].Concat(copies).Where(instance => instance.TypeArguments.Count == type.TypeParametersList.Count && UnionSpecialization.IsClosed(instance.TypeArguments))
                    .Select(UnionSpecialization.InstanceKey).Distinct().Count();
                var count = widths.Count(entry => ReferenceEquals(entry.Definition, type));
                write(type.FullyQualifiedName, type.TypeParametersList, UnionSpecialization.Specializes(type), copies.Count, seen, count);
            }

            foreach(var method in type.MethodsList.Concat(type.OperatorsList))
            {
                member(type.FullyQualifiedName, method, []);
            }
        }

        foreach(var block in SourceTypes.ExtensionsOf(model))
        {
            foreach(var method in block.MethodsList)
            {
                member(block.CarrierName, method, block.TypeParametersList);
            }

            foreach(var property in block.PropertiesList.Where(property => property.Getter is not null))
            {
                member(block.CarrierName, ExtensionPropertyCalls.Getter(property, block, property.Type, closing: null), block.TypeParametersList);
            }
        }

        report.timer.Start();

        void member(string owner, Method method, IReadOnlyList<TypeParameter> block)
        {
            if(block.Count + method.TypeParametersList.Count == 0)
            {
                return;
            }

            var copies = UnionSpecialization.InstancesOf(method);
            var seen = calls[method].Concat(copies).Where(UnionSpecialization.IsClosed).Select(args => string.Join(",", args.Select(arg => arg.FullyQualifiedName))).Distinct().Count();
            var signature = string.Join(",", method.ParametersList.Select(parameter => parameter.Type.FullyQualifiedName));
            write($"{owner}.{method.Name}({signature})", [.. block, .. method.TypeParametersList], UnionSpecialization.Specializes(method), copies.Count, seen, uses.WidthsOf(method).Count);
        }

        void write(string name, IReadOnlyList<TypeParameter> parameters, bool copied, int copies, int seen, int widthCount)
        {
            var route = copied ? "copy" : parameters.Any(parameter => parameter.IsPack) ? "width" : "shared";
            var count = copied ? copies : route == "width" ? widthCount : 1;
            report.rows.Add($"plan\t{name}\t{route}\t{count}\t{seen}");
        }
    }
}