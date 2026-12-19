using ClaudeLiveMessenger.Core;
using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Tests;

public sealed class CSharpSignatureExtractorTests
{
    internal const string Sample = """"
        using System;
        using Godot;

        namespace Demo.Game;

        #region Tipos
        /// <summary>Doc que debe desaparecer.</summary>
        [GlobalClass]
        public partial class Player : CharacterBody2D, IDamageable
        {
            [Export] public float Speed { get; set; } = 300f;
            [Obsolete("no usar")] public int Legacy;
            private int _hp = 100;
            private readonly Dictionary<string, int> _map = new() { { "a", 1 }, { "b", 2 } };
            public int Health => _hp;
            public string this[int i] => i.ToString();
            public event Action? Died;

            public Player(int hp) : base() { _hp = hp; }

            public override void _Ready()
            {
                var s = "texto con { llaves } y \" comillas";
                var v = @"verbatim ""}"" ";
                var t = $"interp {(_hp > 0 ? "vivo {" : "}muerto")} fin";
                var r = """
                    raw } { "comillas"
                    """;
                char ch = '}';
                // comentario con }
                /* bloque { */
                if (_hp > 0) { GD.Print(s + v + t + r + ch); }
            }

            public int Damage(int amount) => _hp -= amount;
            private void Secret() { }
            public static bool operator ==(Player? a, Player? b) => ReferenceEquals(a, b);
            public static bool operator !=(Player? a, Player? b) => !(a == b);
            public int Mana { get => _hp; private set { _hp = value; } }

            private sealed class Hidden { public void Nope() { } }
            public enum State { Idle = 0, Run, Dead }
        }
        #endregion

        public interface IDamageable
        {
            int Damage(int amount);
            bool IsAlive { get; }
        }

        public record Stats(int Hp, int Mp);
        internal static class Util
        {
            public static T Get<T>() where T : class, new() => new T();
        }
        """";

    private static string Extract(string source)
    {
        using var output = new PooledCharBuffer();
        using var scratch = new PooledCharBuffer();
        CSharpSignatureExtractor.Extract(source, output, scratch);
        return output.ToString();
    }

    [Fact]
    public void ProducesExpectedSignatureMap()
    {
        string map = Extract(Sample);
        const string expected = """
            namespace Demo.Game;
            [GlobalClass] public partial class Player : CharacterBody2D, IDamageable {
              [Export] public float Speed { get; set; }
              public int Legacy;
              public int Health { get; }
              public string this[int i] { get; }
              public event Action? Died;
              public Player(int hp) : base();
              public override void _Ready();
              public int Damage(int amount);
              public static bool operator ==(Player? a, Player? b);
              public static bool operator !=(Player? a, Player? b);
              public int Mana { get; private set; }
              public enum State { Idle = 0, Run, Dead }
            }
            public interface IDamageable {
              int Damage(int amount);
              bool IsAlive { get; }
            }
            public record Stats(int Hp, int Mp);
            internal static class Util {
              public static T Get<T>() where T : class, new();
            }

            """;
        Assert.Equal(expected.ReplaceLineEndings("\n"), map);
    }

    [Fact]
    public void DropsPrivateMembersBodiesAndComments()
    {
        string map = Extract(Sample);
        Assert.DoesNotContain("_hp", map, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret", map, StringComparison.Ordinal);
        Assert.DoesNotContain("Hidden", map, StringComparison.Ordinal);
        Assert.DoesNotContain("GD.Print", map, StringComparison.Ordinal);
        Assert.DoesNotContain("summary", map, StringComparison.Ordinal);
        Assert.DoesNotContain("using", map, StringComparison.Ordinal);
        Assert.DoesNotContain("#region", map, StringComparison.Ordinal);
    }

    [Fact]
    public void SignatureMapIsMuchSmallerThanSource()
    {
        string map = Extract(Sample);
        Assert.True(map.Length < Sample.Length * 0.6, $"{map.Length} vs {Sample.Length}");
    }

    [Fact]
    public void ExtractionDoesNotAllocateAfterWarmup()
    {
        using var output = new PooledCharBuffer(16 * 1024);
        using var scratch = new PooledCharBuffer(1024);
        ReadOnlySpan<char> source = Sample;
        CSharpSignatureExtractor.Extract(source, output, scratch);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1_000; i++)
        {
            output.Clear();
            CSharpSignatureExtractor.Extract(source, output, scratch);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Theory]
    [InlineData("\"abc\" x", 5)]
    [InlineData("@\"a\"\"b\" x", 7)]
    [InlineData("$\"{(1 > 0 ? \"}\" : \"{\")}\" x", 24)]
    [InlineData("\"\"\"a\"b\"\"\" x", 9)]
    [InlineData("'\\'' x", 4)]
    [InlineData("@class", 0)]
    public void SkipLiteralFindsTheEnd(string text, int expectedEnd) =>
        Assert.Equal(expectedEnd, CSharpSignatureExtractor.SkipLiteral(text, 0));
}
