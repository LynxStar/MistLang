using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using CompilationUnit = Mist.ProgramModel.Model.CompilationUnit;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The class generated between a .NET class and the Mist classes that derive from it directly, where those classes share a copy
/// closed by one of its protected types. C# lets only a class of that hierarchy declare the copy, and one they all derive from
/// declares it once for all of them. The model holds it only while the specialization that needs it is entered.
/// </summary>
internal sealed class SharedBases : IDisposable
{
    private readonly Dictionary<ClassType, CompilationUnit> generated = new(ReferenceEqualityComparer.Instance);
    private readonly List<(ClassType Entry, MistType Declared)> derived = [];

    public bool Insert(ProgramModelClass model, IReadOnlyCollection<IReadOnlySet<ClassType>> sharing)
    {
        var known = generated.Count;
        var entries = sharing.Where(classes => classes.Select(entry => entry.BaseType!.FullyQualifiedName).Distinct(StringComparer.Ordinal).Count() == 1)
            .SelectMany(classes => classes).ToHashSet();
        var written = entries.Count == 0 ? [] : EmittedSources.Types(model).OfType<ClassType>().Where(entries.Contains).ToList();
        foreach(var group in written.GroupBy(entry => entry.BaseType!.FullyQualifiedName, StringComparer.Ordinal).ToList())
        {
            Declare(model, [.. group]);
        }

        return generated.Count > known;
    }

    public bool Declares(MistType? type)
    {
        return type is ClassType declared && generated.ContainsKey(declared);
    }

    public static void EmitConstructor(Constructor constructor, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var declaring = (ClassType)constructor.DeclaringType!;
        using var closing = TypeEmitter.Substituting(declaring.BaseType is ConstructedType native ? [native] : []);
        var passed = constructor.ParametersList.Select(parameter => DynamicOperands.Forwarded(parameter, constructor));
        writer.WriteLine($"protected {TypeEmitter.CleanName(declaring)}({InitializerConstructors.Parameters(constructor, diagnostics)}) : base({string.Join(", ", passed)})");
        using(writer.Block())
        {
        }
    }

    public void Dispose()
    {
        foreach(var (entry, declared) in derived)
        {
            entry.BaseType = declared;
        }

        foreach(var (type, unit) in generated)
        {
            _ = unit.Types.Remove(type);
        }
    }

    private void Declare(ProgramModelClass model, List<ClassType> entries)
    {
        var (first, native) = (entries[0], entries[0].BaseType!);
        var name = IdentifierSpelling.Generated("__MistBase", UnionSpecialization.Name("", [native]));
        var shared = new ClassType(name, first.NamespaceName, parentScope: null, declaringType: null, declarationNode: null)
        {
            Assembly = first.Assembly,
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Public },
            BaseType = native,
        };
        var constructors = entries.SelectMany(entry => entry.ConstructorsList.Where(constructor => constructor is { Modifiers.IsStatic: false, ChainKind: not ConstructorChainKind.This })
            .Select(constructor => constructor.ChainedConstructor).DefaultIfEmpty()).Distinct().ToList();
        if(!constructors.Exists(constructor => constructor?.ParametersList.Count == 0))
        {
            constructors = [.. constructors.Select(constructor => constructor ?? new Constructor(name, shared, [], shared.Modifiers))];
        }

        foreach(var chained in constructors.OfType<Constructor>())
        {
            shared.ConstructorsList.Add(new Constructor(name, shared, chained.ParametersList, new MemberModifiers { Accessibility = Accessibility.Protected })
            {
                DeclaringType = shared,
                NativeParameterDefaults = chained.NativeParameterDefaults,
            });
        }

        var unit = SourceTypes.UnitsOf(model).Select(source => source.Unit).First(unit => unit.Types.Contains(NestedUnionDependencies.Outermost(first)));
        unit.Types.Add(shared);
        generated.Add(shared, unit);
        foreach(var entry in entries)
        {
            derived.Add((entry, entry.BaseType!));
            entry.BaseType = shared;
        }
    }
}