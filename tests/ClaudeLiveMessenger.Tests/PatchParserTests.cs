using ClaudeLiveMessenger.Core;

namespace ClaudeLiveMessenger.Tests;

public sealed class PatchParserTests
{
    [Fact]
    public void ParsesFileSearchReplaceBlocksInsideFences()
    {
        const string response = """
            Aquí tienes los cambios:

            ```csharp
            FILE: scripts/Player.cs
            <<<<<<< SEARCH
                public int Hp = 10;
            =======
                public int Hp = 20;
            >>>>>>> REPLACE
            <<<<<<< SEARCH
                void A() { }
            =======
            >>>>>>> REPLACE
            ```

            **FILE: scripts/New.cs**
            <<<<<<< SEARCH
            =======
            class New { }
            >>>>>>> REPLACE

            DELETE: scripts/Old.cs
            """;

        PatchParseResult result = PatchParser.Parse(response);

        Assert.Empty(result.Warnings);
        Assert.Equal(3, result.Files.Count);

        FilePatch player = result.Files[0];
        Assert.Equal("scripts/Player.cs", player.RelativePath);
        Assert.Equal(PatchOperation.Modify, player.Operation);
        Assert.Equal(2, player.Hunks.Count);
        Assert.Equal("    public int Hp = 10;", player.Hunks[0].Search);
        Assert.Equal("    public int Hp = 20;", player.Hunks[0].Replace);
        Assert.Equal(string.Empty, player.Hunks[1].Replace);

        Assert.Equal(PatchOperation.Create, result.Files[1].Operation);
        Assert.Equal("class New { }", result.Files[1].Hunks[0].Replace);

        Assert.Equal("scripts/Old.cs", result.Files[2].RelativePath);
        Assert.Equal(PatchOperation.Delete, result.Files[2].Operation);
    }

    [Fact]
    public void UsesBarePathLineBeforeSearchBlock()
    {
        const string response = """
            `scripts/Hud.cs`
            ```csharp
            <<<<<<< SEARCH
            a
            =======
            b
            >>>>>>> REPLACE
            ```
            """;

        FilePatch patch = Assert.Single(PatchParser.Parse(response).Files);
        Assert.Equal("scripts/Hud.cs", patch.RelativePath);
    }

    [Fact]
    public void WarnsWhenBlockHasNoFile()
    {
        PatchParseResult result = PatchParser.Parse("<<<<<<< SEARCH\na\n=======\nb\n>>>>>>> REPLACE\n");
        Assert.True(result.IsEmpty);
        Assert.Single(result.Warnings);
    }

    [Fact]
    public void ParsesUnifiedDiffIncludingNewAndDeletedFiles()
    {
        const string response = """
            ```diff
            --- a/src/Calc.cs
            +++ b/src/Calc.cs
            @@ -1,4 +1,4 @@
             public static class Calc
             {
            -    public static int Add(int a, int b) => a - b;
            +    public static int Add(int a, int b) => a + b;
             }
            --- /dev/null
            +++ b/src/Extra.cs
            @@ -0,0 +1,2 @@
            +// nuevo
            +class Extra { }
            --- a/src/Gone.cs
            +++ /dev/null
            @@ -1 +0,0 @@
            -class Gone { }
            ```
            """;

        PatchParseResult result = PatchParser.Parse(response);
        Assert.Equal(3, result.Files.Count);

        PatchHunk hunk = Assert.Single(result.Files[0].Hunks);
        Assert.Equal("public static class Calc\n{\n    public static int Add(int a, int b) => a - b;\n}", hunk.Search);
        Assert.Equal("public static class Calc\n{\n    public static int Add(int a, int b) => a + b;\n}", hunk.Replace);

        Assert.Equal(PatchOperation.Create, result.Files[1].Operation);
        Assert.Equal("// nuevo\nclass Extra { }", result.Files[1].Hunks[0].Replace);
        Assert.Equal(PatchOperation.Delete, result.Files[2].Operation);
    }
}
