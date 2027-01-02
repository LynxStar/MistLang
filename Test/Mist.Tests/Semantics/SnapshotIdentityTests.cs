using System.Reflection;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using ParameterModifier = Mist.ProgramModel.Model.Enums.ParameterModifier;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class SnapshotIdentityTests
{
    private const string ByValue = "ParameterModifier { IsReadonly = False, IsRef = False, Ownership = Unrestricted, Direction = None, IsScoped = False }";
    private const string ByScopedIn = "ParameterModifier { IsReadonly = True, IsRef = True, Ownership = Unrestricted, Direction = In, IsScoped = True }";

    private readonly ClassType owner = Class("Owner", "Lib");
    private readonly ClassType first = Class("First", "Lib");
    private readonly ClassType second = Class("Second", "Shared", "projects/second/mist.toml");

    [Fact]
    public void TheSelectedTargetDecidesTheSnapshot()
    {
        var selected = typeof(SnapshotIdentityTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        Assert.All([typeof(SnapshotIdentity), typeof(SnapshotSpelling), typeof(ISnapshotFacts)], type => Assert.Equal(selected, type.Assembly.GetName().Name));
        Assert.Equal(typeof(SnapshotIdentity).Assembly == typeof(DiagnosticSnapshot).Assembly, selected == typeof(DiagnosticSnapshot).Assembly.GetName().Name);
    }

    [Theory]
    [InlineData("declared", "Lib:Probe.First")]
    [InlineData("project", "projects/second/mist.toml:Probe.Second")]
    [InlineData("constructed", "Lib:Probe.Box<><Lib:Probe.First,projects/second/mist.toml:Probe.Second>")]
    [InlineData("enclosing", "Lib:Probe.Box<><Lib:Probe.First>.Lib:Probe.Box<><projects/second/mist.toml:Probe.Second>")]
    [InlineData("union", "union(projects/second/mist.toml:Probe.Second,Lib:Probe.First)")]
    [InlineData("tuple", "tuple(projects/second/mist.toml:Probe.Second,Lib:Probe.First)")]
    [InlineData("named tuple", "tuple(projects/second/mist.toml:Probe.Second,Lib:Probe.First)")]
    [InlineData("function", "function(Lib:Probe.First,projects/second/mist.toml:Probe.Second)->Lib:Probe.First:pure=False")]
    [InlineData("pure function", "function()->projects/second/mist.toml:Probe.Second:pure=True")]
    [InlineData("qualified", "<synthetic>:borrowed (Probe.First)")]
    [InlineData("type parameter", "Lib:Probe.Owner:!1:T")]
    [InlineData("pack element", "Lib:Probe.Owner:!1:T[3]")]
    [InlineData("free parameter", "<synthetic>:T")]
    public void EachTypeFormHasItsExactIdentity(string form, string expected)
    {
        var box = Class("Box<>", "Lib");
        IMistType type = form switch
        {
            "declared" => first,
            "project" => second,
            "constructed" => new ConstructedType(box, [first, second]),
            "enclosing" => new ConstructedType(box, [second], new ConstructedType(box, [first])),
            "union" => new UnionType([second, first]),
            "tuple" => new TupleType([second, first]),
            "named tuple" => new NamedTupleType(new TupleType([second, first]), ["x", null]),
            "function" => new FunctionType([first, second], first),
            "pure function" => new FunctionType([], second, isPure: true),
            "qualified" => new QualifiedType(first, OwnershipKind.Borrowed),
            "type parameter" => new TypeParameter("T", 1, owner.Scope, owner),
            "pack element" => new TypeParameter("T", 1, owner.Scope, owner).ElementAt(3),
            "free parameter" => new TypeParameter("T", 1, owner.Scope, null),
            _ => throw new ArgumentOutOfRangeException(nameof(form)),
        };

        Assert.Equal(expected, DiagnosticSnapshot.Type(type).Identity);
    }

    [Theory]
    [InlineData(true, "Lib:Probe.Owner")]
    [InlineData(false, "<synthetic>:<local>")]
    public void AMethodsParameterCarriesTheSignatureWithItsOwnParametersShortened(bool declared, string prefix)
    {
        var method = Method("Run", declared ? owner : null, "T", "U");
        var parameters = method.TypeParametersList;
        method.ParametersList.Add(new Parameter("x", new TupleType([parameters[1], first, parameters[0].ElementAt(2)])));
        method.ParametersList.Add(new Parameter("y", second, new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In, true)));

        var signature = $"{prefix}.Run`2({ByValue}:tuple(!!1,Lib:Probe.First,!!0[2]),{ByScopedIn}:projects/second/mist.toml:Probe.Second)";
        Assert.Equal($"{signature}:!!1:U", DiagnosticSnapshot.Type(parameters[1]).Identity);
        Assert.Equal($"{signature}:!!0:T[2]", DiagnosticSnapshot.Type(parameters[0].ElementAt(2)).Identity);
    }

    [Fact]
    public void OnlyTheSignatureOwnerItselfShortensAParameter()
    {
        var twin = Method("Run", owner, "T");
        var method = Method("Run", owner, "T");
        method.ParametersList.Add(new Parameter("x", twin.TypeParametersList[0]));

        Assert.Equal($"Lib:Probe.Owner.Run`1({ByValue}:Lib:Probe.Owner.Run`1():!!0:T):!!0:T",
            DiagnosticSnapshot.Type(method.TypeParametersList[0]).Identity);
    }

    [Theory]
    [InlineData("method", "Lib:Probe.Owner.Run`1({0}:Lib:Probe.First)")]
    [InlineData("local method", "<local>.Run`1({0}:Lib:Probe.First)")]
    [InlineData("cast", "Lib:Probe.Owner.op_Implicit_Second->projects/second/mist.toml:Probe.Second`0({0}:Lib:Probe.First)")]
    [InlineData("indexer", "Lib:Probe.Owner.Indexer`0({0}:Lib:Probe.First,{0}:projects/second/mist.toml:Probe.Second)")]
    [InlineData("constructor", "Lib:Probe.Owner.Owner`0()")]
    [InlineData("field", "Lib:Probe.Owner.field:Value")]
    [InlineData("local field", "<local>.field:Value")]
    [InlineData("property", "Lib:Probe.Owner.property:Value")]
    [InlineData("local property", "<local>.property:Value")]
    public void EachMemberKindHasItsExactIdentityAndKeepsTheSuppliedSpelling(string kind, string expected)
    {
        var parameter = new Parameter("x", first);
        var symbol = kind switch
        {
            "method" => DiagnosticSnapshot.Symbol(Method("Run", owner, parameter), "shown"),
            "local method" => DiagnosticSnapshot.Symbol(Method("Run", null, parameter), "shown"),
            "cast" => DiagnosticSnapshot.Symbol(new CastOperator(second, parameter, true, default) { DeclaringType = owner }, "shown"),
            "indexer" => DiagnosticSnapshot.Symbol(new Indexer(first, [parameter, new Parameter("y", second)], default) { DeclaringType = owner }, "shown"),
            "constructor" => DiagnosticSnapshot.Symbol(new Constructor("Owner", owner, [], default) { DeclaringType = owner }, "shown"),
            "field" => DiagnosticSnapshot.Symbol(new Field("Value", first, default, default) { DeclaringType = owner }, "shown"),
            "local field" => DiagnosticSnapshot.Symbol(new Field("Value", first, default, default), "shown"),
            "property" => DiagnosticSnapshot.Symbol(new Property("Value", first, default) { DeclaringType = owner }, "shown"),
            "local property" => DiagnosticSnapshot.Symbol(new Property("Value", first, default), "shown"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        Assert.Equal(expected.Replace("{0}", ByValue, StringComparison.Ordinal), symbol.Identity);
        Assert.Equal("shown", symbol.Spelling);
    }

    private static Method Method(string name, ClassType? declaring, params string[] parameterNames)
    {
        var method = new Method(name, Result(), [], default) { DeclaringType = declaring, Scope = new MethodScope(new Scope(null)) };
        foreach(var parameterName in parameterNames)
        {
            method.TypeParametersList.Add(new TypeParameter(parameterName, method.TypeParametersList.Count, method.Scope, null) { DeclaringMethod = method });
        }

        return method;
    }

    private static Method Method(string name, ClassType? declaring, Parameter parameter)
    {
        var method = Method(name, declaring, "T");
        method.ParametersList.Add(parameter);
        return method;
    }

    private static ClassType Result()
    {
        return Class("Result", "Lib");
    }

    private static ClassType Class(string name, string assembly, string? projectPath = null)
    {
        return new ClassType(name, "Probe", new Scope(null), null, null) { Assembly = new MistAssembly(assembly, MistAssemblyKind.Reference, projectPath) };
    }
}