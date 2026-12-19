using Wafl.Pipeline;

namespace Wafl.Tests.Pipeline;

public class TranscriptionHistoryTests
{
    [Fact]
    public void KeepsTwentyNewestWithOriginalAndFormattedText()
    {
        var history = new TranscriptionHistory();
        for (int i = 1; i <= 21; i++)
        {
            history.Add($"wafl {i}", $"Waffle {i}.");
        }

        var entries = history.Snapshot();
        entries.Length.Should().Be(20);
        entries[0].Text.Should().Be("wafl 21");
        entries[^1].Raw.Should().Be("Waffle 2.");
        history.Latest.Should().BeSameAs(entries[0]);
    }

    [Fact]
    public void DeleteTargetsOneOccurrenceAndClearRemovesShortcutText()
    {
        var history = new TranscriptionHistory();
        int changes = 0;
        history.Changed += (_, _) => changes++;
        history.Add("same", "Same.");
        var original = history.Latest;
        history.Add("same", "Same.");
        var snapshot = history.Snapshot();

        history.Delete(snapshot[0]);
        Assert.Single(history.Snapshot()).Should().BeSameAs(original);
        history.Clear();
        history.Latest.Should().BeNull();
        history.Snapshot().Should().BeEmpty();
        changes.Should().Be(4);
    }

    [Fact]
    public void DisablingHistoryKeepsOnlyLatestAndNeverRestoresOlderEntries()
    {
        var history = new TranscriptionHistory();
        history.Add("one", "One.");
        history.Add("two", "Two.");
        history.SetEnabled(false);
        Assert.Single(history.Snapshot()).Text.Should().Be("two");
        history.Add("three", "Three.");
        Assert.Single(history.Snapshot()).Raw.Should().Be("Three.");
        history.SetEnabled(true);
        history.Add("four", "Four.");
        history.Snapshot().Select(entry => entry.Text).Should().Equal("four", "three");
    }
}
