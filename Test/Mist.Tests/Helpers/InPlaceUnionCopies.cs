using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.DeclarationFragments;

namespace Mist.Tests.Helpers;

/// <summary>
/// A top-level generic class <c>Holder</c> and a generic method <c>Api.Run</c>, both over <c>T | string</c>, which a test
/// closes by types nested in <c>Outer</c>.
/// </summary>
internal sealed class InPlaceUnionCopies
{
    private readonly CompilationUnit unit = new() { SourcePath = "probe.mist" };
    private readonly MistAssembly self;

    public InPlaceUnionCopies()
    {
        self = Built.Model.AddSelfAssembly("probe");
        self.CompilationUnits.Add(unit);
        Outer = Declare("Outer", null, Accessibility.Public);
        Api = Declare("Api", null, Accessibility.Public);
        Holder = Declare("Holder<>", null, Accessibility.Public);
        AddUnion(Holder);
    }

    public HandBuiltModel Built { get; } = new();

    public ClassType Outer { get; }

    public ClassType Api { get; }

    public ClassType Holder { get; }

    public ClassType Declare(string name, ClassType? declaring, Accessibility access)
    {
        var type = new ClassType(name, "Probe", new Scope(declaring?.Scope), declaring, null)
        {
            Assembly = self,
            Modifiers = Public with { Accessibility = access },
        };
        if(declaring is null)
        {
            unit.Types.Add(type);
        }

        declaring?.NestedTypes.Add(type);
        _ = Built.Model.RegisterType(type);
        return type;
    }

    public void AddUnion(ClassType owner)
    {
        var parameter = new TypeParameter("T", 0, owner.Scope, owner);
        owner.TypeParametersList.Add(parameter);
        AddField(owner, "Value", Built.Interner.GetOrCreateUnionType([parameter, Built.Type("String")]), Accessibility.Public);
    }

    public static void AddField(ClassType owner, string name, IMistType type, Accessibility access)
    {
        owner.FieldsList.Add(new Field(name, type, OwnershipKind.Unrestricted, Public with { Accessibility = access }) { DeclaringType = owner });
    }

    public void Close(ClassType definition, IMistType argument)
    {
        _ = Built.Interner.GetOrCreateConstructedType(definition, [argument]);
    }

    public Method Run(MemberType owner, Accessibility access, IMistType argument, bool isStatic = true)
    {
        var integer = Built.Type("Int32");
        var run = new Method("Run", integer, [], Public with { Accessibility = access, IsStatic = isStatic })
        {
            DeclaringType = owner,
            Scope = new Scope(owner.Scope),
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(integer, 1), integer)),
        };
        var parameter = new TypeParameter("T", 0, run.Scope!, null) { DeclaringMethod = run };
        run.TypeParametersList.Add(parameter);
        run.ParametersList.Add(new Parameter("value", Built.Interner.GetOrCreateUnionType([parameter, Built.Type("String")])));
        owner.MethodsList.Add(run);
        Built.Model.GenericCalls.Record(run, [argument]);
        return run;
    }
}