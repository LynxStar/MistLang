using System.Text;
using Mist.Backends.CSharpTranspiler.AmbientProvider;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ClrReadonlyMethodProjectionTests
{
    [Theory]
    [InlineData(nameof(Counter.Peek), true)]
    [InlineData(nameof(Counter.Bump), false)]
    [InlineData(nameof(Counter.Make), false)]
    public void AStructMethodIsReadonlyExactlyWhenItsMetadataMarksIt(string name, bool isReadonly)
    {
        var built = new HandBuiltModel();
        var owner = HandBuiltModel.Struct(nameof(Counter));
        var resolver = new AmbientTypeResolver(
            new Dictionary<string, DeclaredType> { [AmbientTypeResolver.BuildFQN(typeof(Counter))] = owner },
            new Dictionary<string, IMistType> { ["System.Int32"] = built.Type("Int32") },
            built.Interner,
            new DiagnosticBag());

        MethodProjector.Project(owner, typeof(Counter), resolver);

        Assert.Equal(isReadonly, owner.MethodsList.Single(method => method.Name == name).Modifiers.IsReadonly);
    }

    [Theory]
    [InlineData(nameof(Queue<>.Peek), true)]
    [InlineData(nameof(Queue<>.Contains), false)]
    [InlineData(nameof(Queue<>.Enqueue), false)]
    public void AClassMethodIsReadonlyExactlyWhenItIsTrustedAndPromisesNothingMore(string name, bool isReadonly)
    {
        var built = new HandBuiltModel();
        var owner = (MemberType)TypeProjector.CreateShell(typeof(Queue<>), "System.Collections.Generic");
        Assert.True(TypeParameterProjector.Initialize(owner, typeof(Queue<>)));
        var resolver = new AmbientTypeResolver(
            new Dictionary<string, DeclaredType> { [AmbientTypeResolver.BuildFQN(typeof(Queue<>))] = owner },
            new[] { "Boolean", "Void" }.ToDictionary(type => $"System.{type}", type => (IMistType)built.Type(type)),
            built.Interner,
            new DiagnosticBag());

        MethodProjector.Project(owner, typeof(Queue<>), resolver);

        var modifiers = owner.MethodsList.Single(method => method.Name == name).Modifiers;
        Assert.Equal((isReadonly, false, false), (modifiers.IsReadonly, modifiers.IsPure, modifiers.IsLocal));
    }

    [Fact]
    public void ATrustedGetterIsReadonlyWhileItsSetterAndItsPurityStayUnpromised()
    {
        var built = new HandBuiltModel();
        var owner = (MemberType)TypeProjector.CreateShell(typeof(StringBuilder), "System.Text");
        var resolver = new AmbientTypeResolver(
            new Dictionary<string, DeclaredType> { [AmbientTypeResolver.BuildFQN(typeof(StringBuilder))] = owner },
            new[] { "Int32", "Char" }.ToDictionary(name => $"System.{name}", name => (IMistType)built.Type(name)),
            built.Interner,
            new DiagnosticBag());

        PropertyProjector.Project(owner, typeof(StringBuilder), resolver);
        IndexerProjector.Project(owner, typeof(StringBuilder), resolver);

        var length = owner.PropertiesList.Single(property => property.Name == nameof(StringBuilder.Length));
        var chars = Assert.Single(owner.IndexersList);
        Assert.All(new[] { length.Getter, chars.Getter },
            getter => Assert.True(getter?.OwnModifiers is { IsReadonly: true, IsPure: false, IsLocal: false, IsClrProjected: true }));
        Assert.All(new[] { length.Setter, chars.Setter }, setter => Assert.True(setter is { OwnModifiers: null }));
        Assert.False(length.Modifiers.IsReadonly || chars.Modifiers.IsReadonly);
    }

    [Theory]
    [InlineData(nameof(Counter.Count), false)]
    [InlineData(nameof(Counter.Shared), true)]
    public void AStructSetterIsReadonlyExactlyWhenItsMetadataMarksIt(string name, bool isReadonly)
    {
        var built = new HandBuiltModel();
        var owner = HandBuiltModel.Struct(nameof(Counter));
        var resolver = new AmbientTypeResolver(
            new Dictionary<string, DeclaredType> { [AmbientTypeResolver.BuildFQN(typeof(Counter))] = owner },
            new Dictionary<string, IMistType> { ["System.Int32"] = built.Type("Int32") },
            built.Interner,
            new DiagnosticBag());

        PropertyProjector.Project(owner, typeof(Counter), resolver);

        Assert.Equal(isReadonly, owner.PropertiesList.Single(property => property.Name == name).Setter?.IsClrReadonly);
    }

    private struct Counter
    {
        private int[] cells;
        private int count;

        public int Count
        {
            readonly get => count;
            set => count = value + 1;
        }

        public readonly int Shared
        {
            get => cells[0];
            set => cells[0] = value;
        }

        public readonly int Peek()
        {
            return count;
        }

        public int Bump()
        {
            return ++count;
        }

        public static Counter Make()
        {
            return new Counter { cells = [0] };
        }
    }
}