using Wafl.Sync;

namespace Wafl.Tests.Sync;

public class PassphraseSuggestionTests
{
    [Fact]
    public void TheWordList_IsTheEffLongList() =>
        PassphraseSuggestion.List.Should().HaveCount(7776).And.OnlyHaveUniqueItems()
            .And.StartWith("abacus").And.EndWith("zoom");

    [Fact]
    public void Next_IsFourWordsFromTheList_PickedAcrossAllOfIt()
    {
        var picks = new Queue<int>([0, 1, 7775, 4000]);
        var lengths = new List<int>();

        string suggestion = PassphraseSuggestion.Next(length =>
        {
            lengths.Add(length);
            return picks.Dequeue();
        });

        suggestion.Should().Be($"abacus abdomen zoom {PassphraseSuggestion.List[4000]}");
        lengths.Should().AllBeEquivalentTo(7776);
    }

    [Fact]
    public void Next_EvenFromTheShortestWords_IsLongEnoughForAPassphrase()
    {
        int shortest = PassphraseSuggestion.List.Select((word, index) => (word.Length, index)).Min().index;

        string suggestion = PassphraseSuggestion.Next(_ => shortest);

        SyncFormLogic.CheckNewPassphrase(suggestion, suggestion).Should().BeNull();
    }
}
