using System.IO;
using Wafl.Infrastructure;

namespace Wafl.Tests.Infrastructure;

public class AutoStartTests
{
    private const string Exe = @"C:\Users\me\AppData\Local\Wafl\current\Wafl.exe";

    private readonly FakeRunKey _runKey = new();

    [Fact]
    public void Apply_On_RegistersTheQuotedExe()
    {
        new AutoStart(_runKey, Exe).Apply(enabled: true);

        _runKey.Values.Should().Equal(new Dictionary<string, string> { [AutoStart.ValueName] = $"\"{Exe}\"" });
    }

    [Fact]
    public void Apply_On_RepointsAnEntryForAnotherExe()
    {
        _runKey.Values[AutoStart.ValueName] = "\"C:\\old\\Wafl.exe\"";

        new AutoStart(_runKey, Exe).Apply(enabled: true);

        _runKey.Values[AutoStart.ValueName].Should().Be($"\"{Exe}\"");
    }

    [Fact]
    public void Apply_On_WhenAlreadyRegistered_LeavesItAlone()
    {
        _runKey.Values[AutoStart.ValueName] = $"\"{Exe}\"";

        new AutoStart(_runKey, Exe).Apply(enabled: true);

        _runKey.Writes.Should().Be(0);
    }

    [Fact]
    public void Apply_Off_RemovesTheEntry_AndIsANoOpWhenThereIsNone()
    {
        _runKey.Values[AutoStart.ValueName] = $"\"{Exe}\"";
        var autoStart = new AutoStart(_runKey, Exe);

        autoStart.Apply(enabled: false);
        autoStart.Apply(enabled: false);

        _runKey.Values.Should().BeEmpty();
        _runKey.Writes.Should().Be(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Apply_RemovesTheEntryFromBeforeTheRename(bool enabled)
    {
        _runKey.Values[AutoStart.LegacyValueName] = "\"C:\\old\\Bishop.Flow.exe\"";

        new AutoStart(_runKey, Exe).Apply(enabled);

        _runKey.Values.Should().NotContainKey(AutoStart.LegacyValueName);
    }

    [Fact]
    public void Apply_RegistryRefused_DoesNotThrow()
    {
        _runKey.Fail = true;

        Action apply = () => new AutoStart(_runKey, Exe).Apply(enabled: true);

        apply.Should().NotThrow();
    }

    private sealed class FakeRunKey : IRunKey
    {
        public Dictionary<string, string> Values { get; } = [];

        public int Writes { get; private set; }

        public bool Fail { get; set; }

        public string? Get(string name) =>
            Fail ? throw new UnauthorizedAccessException() : Values.GetValueOrDefault(name);

        public void Set(string name, string value)
        {
            Writes++;
            Values[name] = value;
        }

        public void Delete(string name)
        {
            Writes++;
            Values.Remove(name);
        }
    }
}
