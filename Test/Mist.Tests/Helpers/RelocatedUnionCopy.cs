using Mist.ProgramModel.Contracts.Types;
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
/// <c>Outer.Middle.Inner</c>, generic over <c>T</c>, exposes <c>T | string</c> and is closed by <c>Outer</c>'s private
/// <c>Token</c>, so its copy moves out to <c>Outer</c>, while its body still names <c>Middle</c>'s restricted <c>Leaf</c>.
/// </summary>
internal sealed class RelocatedUnionCopy
{
    private readonly MistAssembly self;

    public RelocatedUnionCopy(Accessibility access)
    {
        self = Built.Model.AddSelfAssembly("probe");
        Outer = Declare("Outer", null, Accessibility.Public);
        var unit = new CompilationUnit { SourcePath = "outer.mist" };
        unit.Types.Add(Outer);
        self.CompilationUnits.Add(unit);
        var token = Declare("Token", Outer, Accessibility.Private);
        var middle = Declare("Middle", Outer, Accessibility.Public);
        Root = Declare("Root", middle, access);
        Part = Declare("Part", middle, access);
        Leaf = Declare("Leaf", middle, access);
        Leaf.BaseType = Root;
        AddField(Leaf, "Part", Part, Accessibility.Public);
        Hidden = Declare("Hidden", middle, access);
        AddField(Leaf, "Hidden", Hidden, Accessibility.Private);

        var inner = Declare("Inner<>", middle, Accessibility.Public);
        var parameter = new TypeParameter("T", 0, inner.Scope, inner);
        inner.TypeParametersList.Add(parameter);
        var text = Built.Type("String");
        AddField(inner, "Value", Built.Interner.GetOrCreateUnionType([parameter, text]), Accessibility.Public);
        AddField(inner, "Kept", Built.Interner.GetOrCreateUnionType([Leaf, text]), Accessibility.Private);
        var integer = Built.Type("Int32");
        var creation = new NewExpression(HandBuiltModel.Node(), Leaf, [], null, [], []);
        inner.MethodsList.Add(new Method("Go", integer, [], Public)
        {
            DeclaringType = inner,
            Body = HandBuiltModel.Block(new ExpressionStatement(creation), new ReturnStatement(HandBuiltModel.Literal(integer, 1), integer)),
        });
        _ = Built.Interner.GetOrCreateConstructedType(inner, [token]);
    }

    public HandBuiltModel Built { get; } = new();

    public ClassType Outer { get; }

    public ClassType Leaf { get; }

    public ClassType Root { get; }

    public ClassType Part { get; }

    public ClassType Hidden { get; }

    private ClassType Declare(string name, ClassType? declaring, Accessibility access)
    {
        var type = new ClassType(name, "Probe", new Scope(declaring?.Scope), declaring, null)
        {
            Assembly = self,
            Modifiers = Public with { Accessibility = access },
        };
        declaring?.NestedTypes.Add(type);
        _ = Built.Model.RegisterType(type);
        return type;
    }

    private static void AddField(ClassType owner, string name, IMistType type, Accessibility access)
    {
        owner.FieldsList.Add(new Field(name, type, OwnershipKind.Unrestricted, Public with { Accessibility = access }) { DeclaringType = owner });
    }
}