using Mist.Generated;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed class AllocationBindingFragments
{
    public BindingFragments Binding { get; } = new();

    public ClassType Integer => Binding.Built.Type("Int32");

    public Method Size { get; }

    public AllocationBindingFragments()
    {
        foreach(var name in new[] { "Array<,>", "Span<,>", "ReadOnlySpan<,>" })
        {
            MemberType sequence = name == "Array<,>" ? Binding.Built.Type(name)
                : new StructType(name, "Standard", null, null, null) { Modifiers = new MemberModifiers { IsRef = true } };
            sequence.TypeParametersList.Add(new TypeParameter("T", 0, sequence.Scope, sequence));
            sequence.TypeParametersList.Add(new TypeParameter("Length", 1, sequence.Scope, sequence)
            {
                IsDependent = true,
                Domain = HandBuiltModel.Refined(Integer, "ZeroOrPositiveInt"),
            });
            Binding.Register(sequence);
        }

        Size = Binding.Function("Size", Integer);
        var declaration = ParsedSyntax.Parse("int Size() { return 2; }", MistParser.WithPositions.ParseLocalFunctionDeclaration);
        Binding.Scope.DeclareLocalFunction(declaration, Size, Binding.Diagnostics);
    }
}