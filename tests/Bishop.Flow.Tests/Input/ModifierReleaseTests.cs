using Bishop.Flow.Input;

namespace Bishop.Flow.Tests.Input;

public class ModifierReleaseTests
{
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(1);

    [Fact]
    public async Task WaitAsync_NothingHeld_ReturnsTrueAtOnce()
    {
        (await ModifierRelease.WaitAsync(_ => false, TimeSpan.FromSeconds(1), Poll)).Should().BeTrue();
    }

    [Fact]
    public async Task WaitAsync_ModifierReleasedLater_ReturnsTrue()
    {
        int polls = 0;
        bool AltHeldForThreePolls(int vk) => vk == KeyReleaser.VK_MENU && polls++ < 3;

        (await ModifierRelease.WaitAsync(AltHeldForThreePolls, TimeSpan.FromSeconds(5), Poll)).Should().BeTrue();
    }

    [Fact]
    public async Task WaitAsync_ModifierStillHeldAtTimeout_ReturnsFalse()
    {
        (await ModifierRelease.WaitAsync(vk => vk == KeyReleaser.VK_LWIN, TimeSpan.FromMilliseconds(20), Poll))
            .Should().BeFalse();
    }

    [Fact]
    public async Task WaitAsync_IgnoresNonModifierKeys()
    {
        // The chord's own key (V) may still be down; only the modifiers matter.
        (await ModifierRelease.WaitAsync(vk => vk == 0x56, TimeSpan.FromMilliseconds(20), Poll)).Should().BeTrue();
    }
}
