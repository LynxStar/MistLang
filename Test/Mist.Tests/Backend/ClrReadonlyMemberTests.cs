using System.Collections.Frozen;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using Mist.Backends.CSharpTranspiler.AmbientProvider;
using Mist.Common.Diagnostics;
using Mist.Driver;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;

namespace Mist.Tests.Backend;

public sealed class ClrReadonlyMemberTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(typeof(Dictionary<,>), "GetEnumerator()", true)]
    [InlineData(typeof(Dictionary<,>), "get_Count()", true)]
    [InlineData(typeof(Dictionary<,>), "get_Keys()", false)]
    [InlineData(typeof(Dictionary<,>), "ContainsKey(!0)", false)]
    [InlineData(typeof(Dictionary<,>), "get_Item(!0)", false)]
    [InlineData(typeof(Dictionary<,>), "set_Item(!0,!1)", false)]
    [InlineData(typeof(Dictionary<,>), "TryGetValue(!0,!1&)", false)]
    [InlineData(typeof(Dictionary<,>), "Add(!0,!1)", false)]
    [InlineData(typeof(Dictionary<,>), "Clear()", false)]
    [InlineData(typeof(List<>), "get_Item(System.Int32)", true)]
    [InlineData(typeof(List<>), "IndexOf(!0)", false)]
    [InlineData(typeof(KeyValuePair<,>), "get_Value()", true)]
    [InlineData(typeof(KeyValuePair<,>), "ToString()", false)]
    [InlineData(typeof(HashSet<>), "SetEquals(System.Collections.Generic.IEnumerable`1<!0>)", false)]
    [InlineData(typeof(StringBuilder), "get_Length()", true)]
    [InlineData(typeof(StringBuilder), "set_Length(System.Int32)", false)]
    public void OnlyAMemberListedByItsExactSignatureIsTrusted(Type host, string signature, bool trusted)
    {
        var method = Assert.Single(host.GetMethods(), method => ClrReadonlyMembers.SignatureOf(method) == signature);

        Assert.Equal(trusted ? new MemberModifiers { IsReadonly = true } : null, ClrReadonlyMembers.Of(host)!.Promised(method, default));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(typeof(Dictionary<,>.Enumerator))]
    [InlineData(typeof(HashSet<>.Enumerator))]
    [InlineData(typeof(List<>.Enumerator))]
    [InlineData(typeof(Queue<>.Enumerator))]
    [InlineData(typeof(Stack<>.Enumerator))]
    public void AnEnumeratorsMembersPromiseOnlyThatTheyWriteNothingButTheEnumerator(Type enumerator)
    {
        string[] called = ["MoveNext", "get_Current", "Dispose"];

        Assert.All(called, name => Assert.Equal(
            new MemberModifiers { WritesOnlyItsInstance = true },
            ClrReadonlyMembers.Of(enumerator)!.Promised(enumerator.GetMethod(name)!, default)));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(typeof(Open), nameof(Open.Plain), true)]
    [InlineData(typeof(Open), nameof(Open.Overridable), false)]
    [InlineData(typeof(Open), nameof(IDisposable.Dispose), true)]
    [InlineData(typeof(IDisposable), nameof(IDisposable.Dispose), false)]
    [InlineData(typeof(HashSet<>), nameof(HashSet<>.Contains), false)]
    [InlineData(typeof(FrozenDictionary<,>), nameof(FrozenDictionary<,>.ContainsKey), false)]
    [InlineData(typeof(Open), nameof(Open.RunsFunction), false)]
    [InlineData(typeof(Open), nameof(Open.EnumeratesArgument), false)]
    [InlineData(typeof(Open), nameof(Open.FillsArray), false)]
    [InlineData(typeof(Open), nameof(Open.FillsSpan), false)]
    [InlineData(typeof(Open), nameof(Open.ChangesArgument), false)]
    [InlineData(typeof(Open), nameof(Open.AnswersThroughOut), false)]
    [InlineData(typeof(Open), nameof(Open.HandsBackStorage), false)]
    [InlineData(typeof(Open), nameof(Open.HandsBackView), false)]
    [InlineData(typeof(Open), nameof(Open.HandsBackReadonlyStorage), true)]
    public void AMemberThatCouldChangeSomethingCannotBeListed(Type host, string name, bool admitted)
    {
        Assert.Equal(admitted, ClrReadonlyMembers.CanBeListed(host.GetMethod(name)!));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(typeof(List<>), "AddRange(System.Collections.Generic.IEnumerable`1<!0>)", "Elements")]
    [InlineData(typeof(List<>), ".ctor(System.Collections.Generic.IEnumerable`1<!0>)", "Elements")]
    [InlineData(typeof(Convert), "ToBase64String(System.Byte[])", "Elements")]
    [InlineData(typeof(Console), "WriteLine(System.Object)", "Text")]
    [InlineData(typeof(Console), "WriteLine(System.String,System.Object)", "Unknown")]
    [InlineData(typeof(List<>), "CopyTo(!0[])", "Unknown")]
    [InlineData(typeof(List<>), "Add(!0)", "Unknown")]
    public void OnlyAParameterOfAListedMemberOnlyReads(Type host, string signature, string reading)
    {
        var member = Assert.Single(host.GetMembers().OfType<MethodBase>(), member => ClrReadonlyMembers.SignatureOf(member) == signature);

        Assert.Equal(reading, ClrReadonlyMembers.Of(host)!.ReadingOf(member.GetParameters()[0]).ToString());
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(nameof(Open.EnumeratesArgument), "Elements")]
    [InlineData(nameof(Open.Prints), "Text")]
    [InlineData(nameof(Open.PrintsUnlessOverridden), "Unknown")]
    [InlineData(nameof(Open.RunsFunction), "Unknown")]
    [InlineData(nameof(Open.FillsSpan), "Unknown")]
    [InlineData(nameof(Open.ChangesArgument), "Unknown")]
    public void OnlyAPlainParameterCanBeListedAsRead(string name, string reading)
    {
        var method = typeof(Open).GetMethod(name)!;

        Assert.Equal(reading, ClrReadonlyMembers.ReadingOf(method, method.GetParameters()[0].ParameterType).ToString());
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("ThirdParty")]
    [InlineData("System.Runtime")]
    public void ATypeOfTheSameNameFromAnotherPublisherIsNotTrusted(string assembly)
    {
        var lookalike = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(assembly), AssemblyBuilderAccess.RunAndCollect)
            .DefineDynamicModule(assembly).DefineType(typeof(StringBuilder).FullName!).CreateType();

        Assert.Null(ClrReadonlyMembers.Of(lookalike));
    }

    [Fact]
    [Trait("Tier", "3")]
    public void EveryEntryNamesOneMemberOfTheReferencePackThatMeetsTheConditions()
    {
        var diagnostics = new DiagnosticBag();
        var referenceDir = SdkDiscovery.FindReferenceAssemblyPath("net10.0", diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        using var context = new MetadataLoadContext(new PathAssemblyResolver(Directory.GetFiles(referenceDir!, "*.dll")));

        Assert.All(ClrReadonlyMembers.Entries, entry =>
        {
            var declared = context.LoadFromAssemblyName(entry.Reference).GetType(entry.Host.FullName!)!;
            var method = Assert.Single(declared.GetMethods(), method => ClrReadonlyMembers.SignatureOf(method) == entry.Signature);

            Assert.True(ClrReadonlyMembers.CanBeListed(method));
            Assert.Equal(
                new MemberModifiers { IsReadonly = !entry.WritesItsInstance, WritesOnlyItsInstance = entry.WritesItsInstance },
                ClrReadonlyMembers.Of(declared)?.Promised(method, default));
        });
        Assert.All(ClrReadonlyMembers.ReadEntries, entry =>
        {
            var declared = context.LoadFromAssemblyName(entry.Reference).GetType(entry.Host.FullName!)!;
            var member = Assert.Single(declared.GetMembers().OfType<MethodBase>(), member => ClrReadonlyMembers.SignatureOf(member) == entry.Signature);

            Assert.Contains(member.GetParameters(), parameter => ClrReadonlyMembers.Of(declared)!.ReadingOf(parameter) != ArgumentReading.Unknown);
        });
    }

    private class Open : IDisposable
    {
        private readonly int[] storage = [0];

        public int Plain()
        {
            return storage[0];
        }

        public virtual int Overridable()
        {
            return storage[0];
        }

        public void Dispose()
        {
        }

        public int RunsFunction(Func<int> function)
        {
            return function() + storage[0];
        }

        public int EnumeratesArgument(IEnumerable<int> values)
        {
            return values.Count() + storage[0];
        }

        public int Prints(object value)
        {
            return value.ToString()!.Length + storage[0];
        }

        public virtual int PrintsUnlessOverridden(object value)
        {
            return Prints(value);
        }

        public void FillsArray(int[] target)
        {
            storage.CopyTo(target, 0);
        }

        public void FillsSpan(Span<int> target)
        {
            storage.CopyTo(target);
        }

        public void ChangesArgument(ref int target)
        {
            target = storage[0];
        }

        public void AnswersThroughOut(out int answer)
        {
            answer = storage[0];
        }

        public ref int HandsBackStorage()
        {
            return ref storage[0];
        }

        public Span<int> HandsBackView()
        {
            return storage;
        }

        public ref readonly int HandsBackReadonlyStorage()
        {
            return ref storage[0];
        }
    }
}