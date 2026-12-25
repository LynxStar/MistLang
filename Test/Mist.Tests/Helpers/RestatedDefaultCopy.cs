using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.DeclarationFragments;

namespace Mist.Tests.Helpers;

/// <summary>
/// <c>Outer.INest</c> has a default <c>Run</c> whose body alone names its type parameter, in a union that has it written
/// per instance, and the program calls it with <c>Outer</c>'s restricted <c>Inner</c>. A default that is not generic names
/// <c>Inner</c> itself.
/// </summary>
internal sealed class RestatedDefaultCopy
{
    private readonly MistAssembly self;
    private readonly CompilationUnit unit = new() { SourcePath = "outer.mist" };
    private readonly ClassType outer;
    private readonly AbstractType contract;

    public RestatedDefaultCopy(Accessibility access, bool isGeneric = true)
    {
        self = Built.Model.AddSelfAssembly("probe");
        self.CompilationUnits.Add(unit);
        outer = Declare(new ClassType("Outer", "Probe", new Scope(null), null, null), Accessibility.Public);
        Inner = Declare(new ClassType("Inner", "Probe", new Scope(outer.Scope), outer, null), access);
        contract = Declare(new AbstractType("INest", "Probe", new Scope(outer.Scope), outer, null), Accessibility.Public);

        var integer = Built.Type("Int32");
        var parameter = new TypeParameter("T", 0, contract.Scope, null);
        _ = Built.Interner.GetOrCreateUnionType([parameter, Built.Type("String")]);
        var creation = new NewExpression(HandBuiltModel.Node(), isGeneric ? parameter : Inner, [], null, [], []);
        var run = new Method("Run", integer, [], Public)
        {
            DeclaringType = contract,
            Body = HandBuiltModel.Block(new ExpressionStatement(creation), new ReturnStatement(HandBuiltModel.Literal(integer, 1), integer)),
        };
        contract.MethodsList.Add(run);
        if(isGeneric)
        {
            parameter.DeclaringMethod = run;
            run.TypeParametersList.Add(parameter);
            Built.Model.GenericCalls.Record(run, [Inner]);
        }
    }

    public HandBuiltModel Built { get; } = new();

    public ClassType Inner { get; }

    public ClassType ClassTakingTheDefault(bool nested)
    {
        var owner = nested ? outer : null;
        var type = Declare(new ClassType("Taking", "Probe", new Scope(owner?.Scope), owner, null), Accessibility.Public);
        type.BaseAbstractTypes.Add(contract);
        return type;
    }

    public void ClassAnsweringTheSlot()
    {
        var integer = Built.Type("Int32");
        var type = ClassTakingTheDefault(nested: false);
        type.MethodsList.Add(new Method("Run", integer, [], Public) { DeclaringType = type, Body = Returning(HandBuiltModel.Literal(integer, 1)) });
    }

    public StructType StructTakingTheDefault(bool nested)
    {
        var owner = nested ? outer : null;
        var type = Declare(new StructType("Taking", "Probe", new Scope(owner?.Scope), owner, null), Accessibility.Public);
        type.BaseAbstractTypes.Add(contract);
        return type;
    }

    public void StructDerivingFrom(StructType parent)
    {
        _ = Declare(new StructType("Deriving", "Probe", new Scope(null), null, null) { BaseType = parent }, Accessibility.Public);
    }

    private T Declare<T>(T type, Accessibility access) where T : MemberType
    {
        type.Assembly = self;
        type.Modifiers = Public with { Accessibility = access };
        _ = Built.Model.RegisterType(type);
        if(type.DeclaringType is { } declaring)
        {
            declaring.NestedTypes.Add(type);
        }
        else
        {
            unit.Types.Add(type);
        }

        return type;
    }
}