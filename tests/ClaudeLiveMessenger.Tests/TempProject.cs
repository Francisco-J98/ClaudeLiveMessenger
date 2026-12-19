namespace ClaudeLiveMessenger.Tests;

/// <summary>Directorio temporal de proyecto que se borra al terminar el test.</summary>
internal sealed class TempProject : IDisposable
{
    public TempProject(string prefix = "clm-proj-") =>
        Root = ClaudeLiveMessenger.Utilities.PathGuard.NormalizeRoot(Directory.CreateTempSubdirectory(prefix).FullName);

    public string Root { get; }

    public string Write(string relative, string content)
    {
        string full = Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    public void WriteBytes(string relative, byte[] content)
    {
        string full = Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, content);
    }

    public string Read(string relative) => File.ReadAllText(Path.Combine(Root, relative));

    public byte[] ReadBytes(string relative) => File.ReadAllBytes(Path.Combine(Root, relative));

    public bool Exists(string relative) => File.Exists(Path.Combine(Root, relative));

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
