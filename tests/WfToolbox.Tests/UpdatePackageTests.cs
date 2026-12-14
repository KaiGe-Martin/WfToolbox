using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public sealed class UpdatePackageTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory();
    public void Dispose() => _temp.Delete(true);

    [Theory]
    [InlineData("ok")]
    [InlineData("locked")]
    [InlineData("crash")]
    [InlineData("config/settings.json")]
    [InlineData("../escape")]
    public void ReplaceOnlyProgramFilesAndRestoreOnFailure(string scenario)
    {
        var root = _temp.FullName;
        string Local(string name) => Path.Combine(root, name);
        Directory.CreateDirectory(Local("config"));
        File.WriteAllText(Local("config/settings.json"), "personal");
        File.WriteAllText(Local("user.txt"), "keep");
        File.WriteAllText(Local("wf-files.txt"), "obsolete.dll\nWfToolbox.exe");
        File.WriteAllText(Local("obsolete.dll"), "old");
        File.WriteAllText(Local("WfToolbox.exe"), "old");
        using var locked = scenario == "locked" ? File.OpenRead(Local("WfToolbox.exe")) : null;
        using var data = new MemoryStream();
        using (var zip = new ZipArchive(data, ZipArchiveMode.Create, true))
        {
            foreach (var name in new[] { "WfToolbox.exe", "WfToolbox.dll", "wf-files.txt", "assets/new.txt" })
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write("new");
            }
            if (scenario.Contains('/')) zip.CreateEntry(scenario);
        }
        using var archive = new ZipArchive(data);
        void Apply() => UpdatePackage.Install(archive, root, Local("backup"), () =>
        {
            Assert.Equal("new", File.ReadAllText(Local("WfToolbox.exe")));
            Assert.Equal("old", File.ReadAllText(Local("backup/WfToolbox.exe")));
            if (scenario == "crash") throw new IOException("startup failed");
        });
        if (scenario == "ok") Apply();
        else if (scenario.Contains('/')) Assert.Throws<InvalidDataException>(Apply);
        else Assert.ThrowsAny<IOException>(Apply);
        Assert.Equal("personal", File.ReadAllText(Local("config/settings.json")));
        Assert.Equal("keep", File.ReadAllText(Local("user.txt")));
        Assert.Equal(scenario == "ok" ? "new" : "old", File.ReadAllText(Local("WfToolbox.exe")));
        Assert.Equal(scenario != "ok", File.Exists(Local("obsolete.dll")));
        Assert.Equal(scenario == "ok", File.Exists(Local("assets/new.txt")));
        Assert.False(Directory.Exists(Local("backup")));
    }

    [Fact]
    public void RejectsFakeSignaturesAndModifiedDownloads()
    {
        Assert.Throws<InvalidDataException>(() => UpdatePackage.Read("""{"Payload":"e30=","Signature":"AAAA"}"""));
        var file = Path.Combine(_temp.FullName, "download.zip");
        using (ZipFile.Open(file, ZipArchiveMode.Create)) { }
        var package = new UpdatePackage("1.0.0", "", Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))), "");
        using (package.Open(file, false)) { }
        Assert.Throws<InvalidDataException>(() => package.Open(file, true));
        File.AppendAllText(file, "x");
        Assert.Throws<InvalidDataException>(() => package.Open(file, false));
    }
}
