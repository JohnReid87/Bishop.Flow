using System.ComponentModel;
using Wafl.Settings;

namespace Wafl.Tests.Settings;

public class ReplacementWordPickerTests
{
    [Fact]
    public void Words_TrimSentencePunctuationButKeepWhatsInsideAWord()
    {
        var picker = new ReplacementWordPicker("Push the new get package, it's \"much.NET\" in C#... Done?");

        picker.Words.Should().Equal("Push", "the", "new", "get", "package", "it's", "much.NET", "in", "C#", "Done");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ... ?  ")]
    public void Words_AreEmptyWithoutAnyWords(string? transcript) =>
        new ReplacementWordPicker(transcript).Words.Should().BeEmpty();

    [Fact]
    public void Pick_StartsAPhraseThenExtendsItWithTheNextWord()
    {
        var picker = new ReplacementWordPicker("Push the new get package");

        picker.Pick(2, currentReplace: null).Should().Be(("new", false));
        picker.Pick(3, currentReplace: "new").Should().Be(("new get", true));
    }

    [Fact]
    public void Pick_AWordThatIsNotNextStartsANewPhrase()
    {
        var picker = new ReplacementWordPicker("Push the new get package");
        picker.Pick(2, null);

        // Backwards, or skipping a word, isn't a phrase.
        picker.Pick(1, "new").Should().Be(("the", false));
        picker.Pick(3, "the").Should().Be(("get", false));
    }

    [Fact]
    public void Pick_AfterTheReplaceBoxWasEditedStartsANewPhrase()
    {
        var picker = new ReplacementWordPicker("Push the new get package");
        picker.Pick(2, null);

        picker.Pick(3, currentReplace: "news").Should().Be(("get", false));
    }

    [Fact]
    public void Pick_ExtendsWhenTheBoxDiffersOnlyInCaseOrSurroundingSpace()
    {
        var picker = new ReplacementWordPicker("C sharp");
        picker.Pick(0, null);

        picker.Pick(1, currentReplace: " c ").Should().Be(("C sharp", true));
    }

    [Fact]
    public void Pick_WhenTheRowIsGoneStartsANewPhrase()
    {
        var picker = new ReplacementWordPicker("C sharp");
        picker.Pick(0, null);

        picker.Pick(1, currentReplace: null).Should().Be(("sharp", false));
    }

    [Fact]
    public void ReplacementRow_RaisesPropertyChangedOnlyWhenAValueChanges()
    {
        var row = new ReplacementRow();
        var changed = new List<string?>();
        ((INotifyPropertyChanged)row).PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        row.Replace = "waffle";
        row.Replace = "waffle";
        row.With = "Wafl";

        changed.Should().Equal(nameof(ReplacementRow.Replace), nameof(ReplacementRow.With));
    }
}
