using System.IO;
using Wafl.Infrastructure;

namespace Wafl.Tests.Infrastructure;

public sealed class LegacyDataMigrationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wafl-tests", Guid.NewGuid().ToString("N"));

    private string Old => Path.Combine(_root, "Bishop", "Flow");

    private string New => Path.Combine(_root, "Wafl");

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void MoveRoot_NothingOld_DoesNothing()
    {
        LegacyDataMigration.MoveRoot(Old, New).Should().BeEmpty();

        Directory.Exists(New).Should().BeFalse();
    }

    [Fact]
    public void MoveRoot_NoNewFolderYet_MovesEverything_AndRemovesTheOldFolders()
    {
        Write(Old, "models", "parakeet", "model.onnx");
        Write(Old, "logs", "flow-20261214.log");

        LegacyDataMigration.MoveRoot(Old, New).Should().ContainSingle().Which.Should().StartWith("Moved");

        File.Exists(Path.Combine(New, "models", "parakeet", "model.onnx")).Should().BeTrue();
        File.Exists(Path.Combine(New, "logs", "flow-20261214.log")).Should().BeTrue();
        Directory.Exists(Path.Combine(_root, "Bishop")).Should().BeFalse();
    }

    [Fact]
    public void MoveRoot_OtherBishopDataAlongside_IsLeftAlone()
    {
        Write(Old, "settings", "settings.json");
        Write(Path.Combine(_root, "Bishop"), "Other", "keep.txt");

        LegacyDataMigration.MoveRoot(Old, New);

        File.Exists(Path.Combine(_root, "Bishop", "Other", "keep.txt")).Should().BeTrue();
        Directory.Exists(Old).Should().BeFalse();
    }

    [Fact]
    public void MoveRoot_NewFolderAlreadyExists_MergesWhatItLacks_FolderByFolder()
    {
        Write(Old, "clips", "a.wav");
        Write(Old, "models", "gpu", "model.onnx");
        Write(Old, "models", "cpu", "model.onnx");
        Write(New, "models", "cpu", "model.onnx");

        IReadOnlyList<string> report = LegacyDataMigration.MoveRoot(Old, New);

        File.Exists(Path.Combine(New, "clips", "a.wav")).Should().BeTrue();
        File.Exists(Path.Combine(New, "models", "gpu", "model.onnx")).Should().BeTrue();
        File.Exists(Path.Combine(Old, "models", "cpu", "model.onnx")).Should().BeTrue("the copy already there is kept");
        Directory.Exists(Path.Combine(Old, "clips")).Should().BeFalse();
        report.Should().Contain(r => r.StartsWith("Kept"));
    }

    [Fact]
    public void MoveRoot_AFileStillOpen_MovesEverythingElse()
    {
        Write(Old, "clips", "a.wav");
        Write(Old, "logs", "open.log");

        using (File.Open(Path.Combine(Old, "logs", "open.log"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            LegacyDataMigration.MoveRoot(Old, New, attempts: 1, retryDelayMs: 0);
        }

        File.Exists(Path.Combine(New, "clips", "a.wav")).Should().BeTrue();
        File.Exists(Path.Combine(Old, "logs", "open.log")).Should().BeTrue();
    }

    [Fact]
    public void Run_MovesBothRoots()
    {
        var legacy = new AppPaths(Path.Combine(_root, "roaming", "Bishop", "Flow"), Path.Combine(_root, "local", "Bishop", "Flow"));
        var current = new AppPaths(Path.Combine(_root, "roaming", "Wafl"), Path.Combine(_root, "local", "Wafl"));
        Write(legacy.RoamingRoot, "glossary", "glossary.json");
        Write(legacy.LocalRoot, "clips", "a.wav");

        LegacyDataMigration.Run(legacy, current).Should().HaveCount(2);

        File.Exists(Path.Combine(current.GlossaryDirectory, "glossary.json")).Should().BeTrue();
        File.Exists(Path.Combine(current.ClipsDirectory, "a.wav")).Should().BeTrue();
    }

    private static void Write(string root, params string[] parts)
    {
        string path = Path.Combine([root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
    }
}
